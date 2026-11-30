using Nexabode.Services;

public class RecordActionRulesTests
{
    [Fact]
    public void ChargeVoid_IsRefusedWhenPaymentsAreApplied_OrAlreadyVoided()
    {
        Assert.Null(RecordActionRules.ChargeVoidBlocked(isVoided: false, hasPayments: false));
        Assert.Contains("payments", RecordActionRules.ChargeVoidBlocked(false, true));
        Assert.Contains("already voided", RecordActionRules.ChargeVoidBlocked(true, false));
    }

    [Fact]
    public void ChargeRestore_NeedsAVoidedCharge_AndAnActiveBillForShares()
    {
        Assert.Null(RecordActionRules.ChargeRestoreBlocked(true, false, false, false));
        Assert.Contains("not voided", RecordActionRules.ChargeRestoreBlocked(false, false, false, false));
        Assert.Contains("Restore the bill", RecordActionRules.ChargeRestoreBlocked(true, true, true, false), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("active share", RecordActionRules.ChargeRestoreBlocked(true, true, false, true));
    }

    [Fact]
    public void BillRules()
    {
        Assert.Null(RecordActionRules.BillVoidBlocked(false, false));
        Assert.NotNull(RecordActionRules.BillVoidBlocked(false, true));
        Assert.NotNull(RecordActionRules.BillVoidBlocked(true, false));
        Assert.Null(RecordActionRules.BillRestoreBlocked(true));
        Assert.NotNull(RecordActionRules.BillRestoreBlocked(false));
    }

    [Fact]
    public void PaymentRestore_NeedsEnoughUnpaidCharges_AndEnoughDeposit()
    {
        Assert.Null(RecordActionRules.PaymentRestoreBlocked(true, 500m, 500m, false, 0m, false));
        Assert.Null(RecordActionRules.PaymentRestoreBlocked(true, 500m, 900m, false, 0m, false));
        Assert.NotNull(RecordActionRules.PaymentRestoreBlocked(false, 500m, 900m, false, 0m, false));   // not voided
        Assert.NotNull(RecordActionRules.PaymentRestoreBlocked(true, 500m, 0m, false, 0m, false));      // nothing to pay
        Assert.NotNull(RecordActionRules.PaymentRestoreBlocked(true, 500m, 499m, false, 0m, false));    // would not fit
        Assert.NotNull(RecordActionRules.PaymentRestoreBlocked(true, 500m, 900m, true, 100m, false));   // deposit too small
        Assert.Null(RecordActionRules.PaymentRestoreBlocked(true, 500m, 900m, true, 500m, false));
        Assert.NotNull(RecordActionRules.PaymentRestoreBlocked(true, 500m, 900m, false, 0m, true));     // old refund cannot be undone
    }

    [Fact]
    public void Reasons_NeedRealCharacters()
    {
        Assert.NotNull(RecordActionRules.ReasonError(".", "voiding the charge"));
        Assert.Contains("voiding the charge", RecordActionRules.ReasonError("", "voiding the charge"));
        Assert.Null(RecordActionRules.ReasonError("Entered twice", "voiding the charge"));
    }
}
