using Nexabode.Services;

public class PickerChoicesTests
{
    // ---------- Payment methods ----------

    [Fact]
    public void RecordingOffersDeposit_AndNothingElseIsTypedIn()
    {
        var list = PaymentMethods.ForRecording;
        Assert.Equal(new[] { "Cash", "GCash", "Bank transfer", "Deposit", "Other" }, list);
        Assert.Contains(DepositPaymentRules.Method, list);
    }

    [Fact]
    public void EditingAnOrdinaryPayment_DoesNotOfferDeposit()
    {
        var list = PaymentMethods.ForEditing("GCash", fromDeposit: false);
        Assert.Equal(new[] { "Cash", "GCash", "Bank transfer", "Other" }, list);
    }

    [Fact]
    public void EditingAPaymentFromTheDeposit_KeepsItsMethod()
    {
        Assert.Equal(new[] { "Deposit" }, PaymentMethods.ForEditing("Deposit", fromDeposit: true));
        Assert.Equal(new[] { "Deposit" }, PaymentMethods.ForEditing("", fromDeposit: true));
        Assert.Equal(new[] { "Deposit" }, PaymentMethods.ForEditing(null, fromDeposit: true));
    }

    [Fact]
    public void AnOlderTypedMethod_StaysChoosable_SoSavingDoesNotChangeIt()
    {
        var list = PaymentMethods.ForEditing("  Maya ", fromDeposit: false);
        Assert.Equal("Maya", list[0]);
        Assert.Equal(5, list.Length);
    }

    [Theory]
    [InlineData("cash")]
    [InlineData("GCASH")]
    [InlineData("bank transfer")]
    public void AMethodInADifferentCase_IsNotListedTwice(string current)
    {
        Assert.Equal(4, PaymentMethods.ForEditing(current, fromDeposit: false).Length);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void APaymentWithNoMethod_ShowsNotSpecified_AndStaysWithoutOne(string? current)
    {
        var list = PaymentMethods.ForEditing(current, fromDeposit: false);
        Assert.Equal(PaymentMethods.NotSpecified, list[0]);
        Assert.Equal("", PaymentMethods.FromChoice(list[0]));
    }

    [Theory]
    [InlineData("Cash", "Cash")]
    [InlineData("  GCash ", "GCash")]
    [InlineData("Not specified", "")]
    [InlineData(null, "")]
    public void FromChoice_GivesTheMethodToSave(string? choice, string expected) =>
        Assert.Equal(expected, PaymentMethods.FromChoice(choice));

    // ---------- Utility types ----------

    [Fact]
    public void NewBillsOfferTheStandardKinds()
    {
        Assert.Equal(new[] { "Electricity", "Water", "Internet", "Other" }, UtilityTypes.Standard);
    }

    [Fact]
    public void EditingABill_ListsTheStandardKinds()
    {
        Assert.Equal(UtilityTypes.Standard, UtilityTypes.ForEditing("Water"));
        Assert.Equal(UtilityTypes.Standard, UtilityTypes.ForEditing("electricity"));
    }

    [Fact]
    public void ABillOfAnOlderTypedKind_KeepsItsKindAsAChoice()
    {
        var list = UtilityTypes.ForEditing(" Gas ");
        Assert.Equal("Gas", list[0]);
        Assert.Equal(5, list.Length);
    }
}
