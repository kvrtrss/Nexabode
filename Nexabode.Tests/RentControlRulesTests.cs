using Nexabode.Services;

public class RentControlRulesTests
{
    // The defaults of 2026: warnings on, a 1% cap, rent up to 10,000 covered.
    private static RentIncreaseCheck? Check(decimal original, decimal now, decimal cap = 1m, decimal limit = 10000m, bool on = true) =>
        RentControlRules.CheckIncrease(on, original, now, cap, limit);

    // ---------- Rent increase ----------

    [Fact]
    public void AnIncreaseOverTheCap_Warns()
    {
        var check = Check(8000m, 8081m);
        Assert.NotNull(check);
        Assert.Equal(8000m, check!.OldRent);
        Assert.Equal(8081m, check.NewRent);
        Assert.Equal(81m, check.Increase);
        Assert.Equal(1.01m, check.Percent);
        Assert.Equal(8080m, check.AllowedMax);
    }

    [Fact]
    public void AnIncreaseExactlyAtTheCap_DoesNotWarn() => Assert.Null(Check(8000m, 8080m));

    [Theory]
    [InlineData(8000, 8000)]
    [InlineData(8000, 7999.99)]
    [InlineData(8000, 5000)]
    public void AnUnchangedOrLoweredRent_NeverWarns(double original, double now) =>
        Assert.Null(Check((decimal)original, (decimal)now));

    [Fact]
    public void ALoweredRent_NeverWarns_EvenWithACapOfZero() => Assert.Null(Check(8000m, 7000m, cap: 0m));

    [Fact]
    public void ACapOfZero_WarnsOnAnyIncrease()
    {
        Assert.Null(Check(5000m, 5000m, cap: 0m));
        Assert.NotNull(Check(5000m, 5000.01m, cap: 0m));
    }

    [Fact]
    public void TheCapComesFromTheSetting_NotFromTheCode()
    {
        // 2.3% of 8,000 is 184, so 8,184 is allowed and one centavo more is not.
        Assert.Null(Check(8000m, 8184m, cap: 2.3m));
        Assert.NotNull(Check(8000m, 8184.01m, cap: 2.3m));
    }

    [Fact]
    public void ThePercentShown_IsTheRealIncrease_NotTheCap()
    {
        var check = Check(8000m, 8160m);
        Assert.Equal(160m, check!.Increase);
        Assert.Equal(2m, check.Percent);
    }

    // ---------- Coverage ----------

    [Fact]
    public void OriginalRentAtTheLimit_IsCovered() => Assert.NotNull(Check(10000m, 10101m));

    [Fact]
    public void OriginalRentAboveTheLimit_DoesNotWarn()
    {
        Assert.Null(Check(10000.01m, 20000m));
        Assert.Null(Check(12000m, 15000m));
    }

    [Fact]
    public void CoverageUsesTheOriginalRent_NotTheNewOne() =>
        Assert.NotNull(Check(9999m, 20000m));   // the new rent is far above the limit, the old one was covered

    [Fact]
    public void TheCoverageLimitComesFromTheSetting()
    {
        Assert.Null(Check(8000m, 9000m, limit: 5000m));
        Assert.NotNull(Check(8000m, 9000m, limit: 8000m));
    }

    [Fact]
    public void WarningsOff_NeverWarn()
    {
        Assert.Null(Check(8000m, 9000m, on: false));
        Assert.False(RentControlRules.DepositTooHigh(false, 99999m, 5000m, 2, 10000m));
    }

    [Fact]
    public void AStayWithNoRentToCompareWith_DoesNotWarn() => Assert.Null(Check(0m, 5000m));

    // ---------- Rounding ----------

    [Fact]
    public void TheAllowedMaximum_IsRoundedToTwoPlaces()
    {
        // 1,234.50 + 1% = 1,246.845, exactly halfway, which rounds to the even centavo: 1,246.84.
        Assert.Null(Check(1234.50m, 1246.84m));
        var check = Check(1234.50m, 1246.85m);
        Assert.Equal(1246.84m, check!.AllowedMax);
    }

    [Fact]
    public void TheNewRent_IsRoundedToTwoPlacesBeforeComparing()
    {
        Assert.Null(Check(8000m, 8080.004m));      // rounds to 8,080.00
        Assert.Null(Check(8000m, 8080.005m));      // exactly halfway: rounds to the even centavo, 8,080.00
        Assert.NotNull(Check(8000m, 8080.006m));   // rounds to 8,080.01
    }

    // ---------- Edited rent charges (Rent Billing, Billing Charges) ----------

    private static RentIncreaseCheck? Charge(decimal agreed, decimal oldAmount, decimal now, bool on = true) =>
        RentControlRules.CheckChargeIncrease(on, agreed, oldAmount, now, 1m, 10000m);

    [Fact]
    public void ARentChargeRaisedAboveTheAgreedRentPlusTheCap_Warns()
    {
        var check = Charge(1500m, 1500m, 11009m);
        Assert.NotNull(check);
        Assert.Equal(1500m, check!.OldRent);
        Assert.Equal(1515m, check.AllowedMax);
    }

    [Fact]
    public void ALoweredOrUnchangedCharge_NeverWarns()
    {
        Assert.Null(Charge(1500m, 1500m, 1500m));
        Assert.Null(Charge(1500m, 2000m, 1900m));   // still above the cap, but it was lowered
    }

    [Fact]
    public void ACorrectedPartMonthCharge_UpToTheAgreedRent_DoesNotWarn() =>
        Assert.Null(Charge(1500m, 1000m, 1500m));

    [Fact]
    public void AChargeRaisedWithinTheCap_DoesNotWarn() => Assert.Null(Charge(1500m, 1500m, 1515m));

    [Fact]
    public void ARentChargeWithWarningsOff_OrAgreedRentOverTheLimit_DoesNotWarn()
    {
        Assert.Null(Charge(1500m, 1500m, 11009m, on: false));
        Assert.Null(Charge(12000m, 12000m, 20000m));
    }

    // ---------- Edited bed rent ----------

    [Fact]
    public void ABedRaisedAboveTheCap_WarnsOnlyWhenATenantIsStaying()
    {
        Assert.NotNull(RentControlRules.CheckBedIncrease(true, true, 1500m, 11000m, 1m, 10000m));
        Assert.Null(RentControlRules.CheckBedIncrease(true, false, 1500m, 11000m, 1m, 10000m));
        Assert.Null(RentControlRules.CheckBedIncrease(true, true, 1500m, 1000m, 1m, 10000m));
        Assert.Null(RentControlRules.CheckBedIncrease(false, true, 1500m, 11000m, 1m, 10000m));
    }

    [Fact]
    public void TheBedMessage_SaysTheTenantsAgreedRentIsNotChanged()
    {
        var text = RentControlRules.BedIncreaseMessage(RentControlRules.CheckBedIncrease(true, true, 1500m, 11000m, 1m, 10000m)!, 1m);
        Assert.Contains("\u20B111,000.00", text);
        Assert.Contains("\u20B11,515.00", text);
        Assert.Contains("does not change the rent they agreed to", text);
    }

    // ---------- Deposit ----------

    [Fact]
    public void ADepositOfExactlyTheMaximumMonths_DoesNotWarn() =>
        Assert.False(RentControlRules.DepositTooHigh(true, 10000m, 5000m, 2, 10000m));

    [Fact]
    public void ADepositAboveTheMaximumMonths_Warns()
    {
        Assert.True(RentControlRules.DepositTooHigh(true, 10000.01m, 5000m, 2, 10000m));
        Assert.True(RentControlRules.DepositTooHigh(true, 15000m, 5000m, 2, 10000m));
    }

    [Fact]
    public void TheDepositLimit_ComesFromTheSetting()
    {
        Assert.False(RentControlRules.DepositTooHigh(true, 15000m, 5000m, 3, 10000m));
        Assert.True(RentControlRules.DepositTooHigh(true, 5001m, 5000m, 1, 10000m));
        Assert.False(RentControlRules.DepositTooHigh(true, 5000m, 5000m, 1, 10000m));
    }

    [Fact]
    public void ANoDeposit_NeverWarns()
    {
        Assert.False(RentControlRules.DepositTooHigh(true, 0m, 5000m, 2, 10000m));
        Assert.False(RentControlRules.DepositTooHigh(true, 0m, 5000m, 0, 10000m));
        Assert.True(RentControlRules.DepositTooHigh(true, 1m, 5000m, 0, 10000m));
    }

    [Fact]
    public void TheDepositLimit_UsesTheRentRoundedToTwoPlaces() =>
        Assert.Equal(2469.12m, RentControlRules.DepositLimit(1234.565m, 2));   // halfway rounds to even: 1,234.56 x 2

    // ---------- Settings checks ----------

    [Fact]
    public void ValidSettings_HaveNoError() => Assert.Null(RentControlRules.SettingsError(1m, 10000m, 2, 2026));

    [Theory]
    [InlineData(0, true)]
    [InlineData(100, true)]
    [InlineData(-0.01, false)]
    [InlineData(100.01, false)]
    public void TheCap_MustBeFromZeroTo100(double cap, bool ok) =>
        Assert.Equal(ok, RentControlRules.SettingsError((decimal)cap, 10000m, 2, 2026) == null);

    [Theory]
    [InlineData(0.01, true)]
    [InlineData(0, false)]
    [InlineData(-5, false)]
    public void TheLimit_MustBeMoreThanZero(double limit, bool ok) =>
        Assert.Equal(ok, RentControlRules.SettingsError(1m, (decimal)limit, 2, 2026) == null);

    [Theory]
    [InlineData(0, true)]
    [InlineData(12, true)]
    [InlineData(-1, false)]
    [InlineData(13, false)]
    public void TheDepositMonths_MustBeFromZeroTo12(int months, bool ok) =>
        Assert.Equal(ok, RentControlRules.SettingsError(1m, 10000m, months, 2026) == null);

    [Theory]
    [InlineData(2000, true)]
    [InlineData(2100, true)]
    [InlineData(1999, false)]
    [InlineData(2101, false)]
    public void TheYear_MustBeAReasonableYear(int year, bool ok) =>
        Assert.Equal(ok, RentControlRules.SettingsError(1m, 10000m, 2, year) == null);

    // ---------- Out-of-date reminder ----------

    [Theory]
    [InlineData(true, 2027, 2026, true)]
    [InlineData(true, 2026, 2026, false)]
    [InlineData(true, 2025, 2026, false)]
    [InlineData(false, 2027, 2026, false)]
    public void TheReminder_AppearsOnlyAfterTheRatesYear(bool on, int now, int ratesYear, bool expected) =>
        Assert.Equal(expected, RentControlRules.RatesOutdated(on, now, ratesYear));

    [Fact]
    public void TheReminderText_NamesTheYear() =>
        Assert.Equal("Rent control rates were last set for 2026. Check for this year's resolution.",
                     RentControlRules.OutdatedText(2026));

    // ---------- Wording ----------

    [Fact]
    public void TheIncreaseMessage_ShowsTheNumbersAndLeavesTheDecisionToTheOwner()
    {
        var check = Check(8000m, 8160m)!;
        var text = RentControlRules.IncreaseMessage(check, 1m);
        Assert.Contains("\u20B18,160.00", text);
        Assert.Contains("\u20B18,000.00", text);
        Assert.Contains("\u20B1160.00", text);
        Assert.Contains("(2%)", text);
        Assert.Contains("(1%)", text);
        Assert.Contains("\u20B18,080.00", text);
        Assert.Contains("covered units", text);
        Assert.Contains("Owner decides", text);
    }

    [Fact]
    public void TheIncreaseNote_ForTheChangeHistory_HasBothRentsAndTheMaximum()
    {
        var note = RentControlRules.IncreaseNote(Check(8000m, 8160m)!);
        Assert.Contains("acknowledged", note);
        Assert.Contains("\u20B18,000.00", note);
        Assert.Contains("\u20B18,160.00", note);
        Assert.Contains("\u20B18,080.00", note);
    }

    [Fact]
    public void ADeposit_OnlyWarnsForAUnitWithinTheCoverageLimit()
    {
        // 25,000 rent with a 75,000 deposit is 3 months, but the unit is above the 10,000 limit: not covered.
        Assert.False(RentControlRules.DepositTooHigh(true, 75000m, 25000m, 2, 10000m));
        // 10,000 is at the limit, so it is covered; 10,000.01 is not.
        Assert.True(RentControlRules.DepositTooHigh(true, 30000m, 10000m, 2, 10000m));
        Assert.False(RentControlRules.DepositTooHigh(true, 30000m, 10000.01m, 2, 10000m));
    }

    [Fact]
    public void TheDepositCoverageLimit_ComesFromTheSetting()
    {
        Assert.True(RentControlRules.DepositTooHigh(true, 16000m, 5000m, 2, 5000m));    // at the limit: covered
        Assert.False(RentControlRules.DepositTooHigh(true, 16000m, 5000m, 2, 4999m));   // limit lowered: not covered
    }

    [Fact]
    public void TheMoveInHint_ShowsOnlyWithinCoverage_AndUsesTheSettings()
    {
        var hint = RentControlRules.MoveInHint(true, 10000m, 1m, 10000m);
        Assert.NotNull(hint);
        Assert.Contains("₱10,000.00", hint);
        Assert.Contains("1%", hint);
        Assert.Contains("reminder", hint);

        Assert.Contains("2.5%", RentControlRules.MoveInHint(true, 800m, 2.5m, 10000m));
        Assert.Null(RentControlRules.MoveInHint(true, 10000.01m, 1m, 10000m));   // above the limit: nothing
        Assert.Null(RentControlRules.MoveInHint(false, 5000m, 1m, 10000m));      // warnings off: nothing
        Assert.Null(RentControlRules.MoveInHint(true, 0m, 1m, 10000m));          // no rent typed yet: nothing
    }

    [Fact]
    public void TheDepositWording_FollowsTheSetting()
    {
        Assert.Equal("Deposit above 2 months' rent", RentControlRules.DepositTitle(2));
        Assert.Equal("Deposit above 1 month's rent", RentControlRules.DepositTitle(1));
        var text = RentControlRules.DepositMessage(15000m, 5000m, 2);
        Assert.Contains("\u20B115,000.00", text);
        Assert.Contains("\u20B110,000.00", text);
        Assert.Contains("2 months'", text);
        Assert.Contains("RA 9653, Section 7", text);
    }
}
