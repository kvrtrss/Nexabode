using Nexabode.Services;

public class DepositPaymentRulesTests
{
    [Theory]
    [InlineData("Deposit", true)]
    [InlineData("deposit", true)]
    [InlineData("  DEPOSIT ", true)]
    [InlineData("Cash", false)]
    [InlineData("Deposit refund", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void DepositMethod_IsRecognisedHoweverItIsTyped(string? method, bool expected) =>
        Assert.Equal(expected, DepositPaymentRules.IsDepositMethod(method));

    [Fact]
    public void NoDeposit_StopsThePayment()
    {
        Assert.Contains("no deposit", DepositPaymentRules.BlockedReason(held: 0m, amount: 500m, change: 0m, applied: 500m));
        Assert.Contains("no deposit", DepositPaymentRules.BlockedReason(held: -1m, amount: 500m, change: 0m, applied: 500m));
    }

    [Fact]
    public void MoreThanTheDepositHeld_StopsThePayment()
    {
        var reason = DepositPaymentRules.BlockedReason(held: 1000m, amount: 1500m, change: 0m, applied: 1500m);
        Assert.Contains("1,000.00", reason);
    }

    [Fact]
    public void ADepositPayment_CannotGiveChange()
    {
        var reason = DepositPaymentRules.BlockedReason(held: 2000m, amount: 1000m, change: 250m, applied: 750m);
        Assert.Contains("cannot give change", reason);
        Assert.Contains("750.00", reason);
    }

    [Fact]
    public void AnAmountWithinTheDepositAndTheCharges_IsAllowed()
    {
        Assert.Null(DepositPaymentRules.BlockedReason(held: 1750m, amount: 1750m, change: 0m, applied: 1750m));
        Assert.Null(DepositPaymentRules.BlockedReason(held: 1750m, amount: 100m, change: 0m, applied: 100m));
    }

    [Fact]
    public void HeldText_IsShort()
    {
        Assert.Equal("No deposit held.", DepositPaymentRules.HeldText(0m));
        Assert.Contains("1,750.00", DepositPaymentRules.HeldText(1750m));
    }

    [Fact]
    public void ConfirmText_ShowsWhatIsLeft()
    {
        var text = DepositPaymentRules.ConfirmText("Maria", 1750m, 500m, 2, "oldest charges first");
        Assert.Contains("1,250.00", text);   // what is left
        Assert.Contains("2 charges", text);
        Assert.Contains("voided", text);
    }
}
