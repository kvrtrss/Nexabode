using Nexabode.Services;

public class PhoneRulesTests
{
    // ---------- While typing ----------

    [Theory]
    [InlineData("", "")]
    [InlineData("0", "0")]
    [InlineData("09", "09")]
    [InlineData("0917", "0917")]
    [InlineData("09175", "0917 5")]
    [InlineData("0917555", "0917 555")]
    [InlineData("09175550", "0917 555 0")]
    [InlineData("09175550102", "0917 555 0102")]
    [InlineData("0917 555 0102", "0917 555 0102")]          // typing it again changes nothing
    [InlineData("0917-555-0102", "0917 555 0102")]
    [InlineData("(0917) 555.0102", "0917 555 0102")]
    [InlineData("9175550102", "0917 555 0102")]             // the 0 is added
    [InlineData("9", "09")]
    public void Mobile_IsSpacedAsItIsTyped(string typed, string shown) =>
        Assert.Equal(shown, PhoneRules.FormatLive(typed));

    [Fact]
    public void TooManyDigits_AreNotAccepted()
    {
        Assert.Equal("0917 555 0102", PhoneRules.FormatLive("091755501022222"));
        Assert.Equal("(02) 8123 4567", PhoneRules.FormatLive("028123456789"));

        // Any long run of digits stops at the longest a Philippine number can be.
        Assert.Equal("(042) 342 3424", PhoneRules.FormatLive("4234234243243"));
    }

    [Theory]
    [InlineData("02", "02")]
    [InlineData("028", "(02) 8")]
    [InlineData("0281234567", "(02) 8123 4567")]
    [InlineData("02812345678999", "(02) 8123 4567")]
    [InlineData("281234567", "(02) 8123 4567")]
    [InlineData("032", "032")]
    [InlineData("0321", "(032) 1")]
    [InlineData("0321234567", "(032) 123 4567")]
    [InlineData("03212345678", "(032) 123 4567")]
    [InlineData("0741234567", "(074) 123 4567")]
    public void Landlines_GetTheirBracketsAndGroups(string typed, string shown) =>
        Assert.Equal(shown, PhoneRules.FormatLive(typed));

    [Theory]
    [InlineData("+", "+")]
    [InlineData("+6", "+6")]
    [InlineData("+63", "+63")]
    [InlineData("+639", "+63 9")]
    [InlineData("+639175550102", "+63 917 555 0102")]
    [InlineData("+63 917 555 0102", "+63 917 555 0102")]
    [InlineData("639175550102", "+63 917 555 0102")]        // 63 without the + is the same
    [InlineData("+6391755501029999", "+63 917 555 0102")]
    [InlineData("+6328123456", "+63 2 8123 456")]
    [InlineData("+63281234567", "+63 2 8123 4567")]
    [InlineData("+63321234567", "+63 32 123 4567")]
    public void CountryCode_IsRecognisedAndFormatted(string typed, string shown) =>
        Assert.Equal(shown, PhoneRules.FormatLive(typed));

    [Theory]
    [InlineData("1", "")]                    // nothing starts with 1
    [InlineData("01", "0")]                  // 01 and 00 are not area codes
    [InlineData("00", "0")]
    [InlineData("+1", "+")]                  // only +63
    [InlineData("+64", "+6")]
    [InlineData("+630", "+63")]
    [InlineData("abc", "")]
    [InlineData("0917abc0102", "0917 010 2")]  // letters are ignored
    public void ImpossibleKeys_AreRefused(string typed, string shown) =>
        Assert.Equal(shown, PhoneRules.FormatLive(typed));

    [Fact]
    public void FormatLive_OfItsOwnResult_ChangesNothing()
    {
        foreach (var typed in new[] { "0", "0917 5", "(02) 8", "(032) 123 4", "+63 2 8123 4", "+63 32 123 4567", "0917 555 0102" })
            Assert.Equal(typed, PhoneRules.FormatLive(typed));
    }

    // ---------- When the form is saved ----------

    [Theory]
    [InlineData("09175550102", "0917 555 0102")]
    [InlineData("0917-555-0102", "0917 555 0102")]
    [InlineData("9175550102", "0917 555 0102")]
    [InlineData("+63 917 555 0102", "+63 917 555 0102")]
    [InlineData("639175550102", "+63 917 555 0102")]
    [InlineData("0281234567", "(02) 8123 4567")]
    [InlineData("(02) 8123-4567", "(02) 8123 4567")]
    [InlineData("+63 2 8123 4567", "+63 2 8123 4567")]
    [InlineData("0321234567", "(032) 123 4567")]
    [InlineData("+63 32 123 4567", "+63 32 123 4567")]
    public void CompleteNumbers_AreSavedInTheStandardForm(string typed, string expected)
    {
        var r = PhoneRules.Parse(typed);
        Assert.True(r.Ok);
        Assert.Equal(expected, r.Value);
    }

    [Fact]
    public void Empty_IsFine_BecauseTheFieldIsOptional()
    {
        Assert.True(PhoneRules.Parse("").Ok);
        Assert.True(PhoneRules.Parse("   ").Ok);
        Assert.True(PhoneRules.Parse(null).Ok);
    }

    [Theory]
    [InlineData("0917 555")]               // not complete
    [InlineData("0917 555 010")]
    [InlineData("(02) 8123 45")]
    [InlineData("+63 917 555")]
    [InlineData("0917 555 0102 3")]        // too long
    [InlineData("091755501022222")]
    [InlineData("12345")]
    [InlineData("0100000000")]             // 01 is no area code
    [InlineData("+1 415 555 2671")]        // not a Philippine number
    [InlineData("+63")]
    [InlineData("0917 555 01O2")]          // a letter O
    [InlineData("call me")]
    [InlineData("0917#5550102")]
    public void WrongOrIncompleteNumbers_AreRefused(string typed)
    {
        var r = PhoneRules.Parse(typed);
        Assert.False(r.Ok);
        Assert.False(string.IsNullOrWhiteSpace(r.Error));
    }

    [Fact]
    public void Messages_AreShort()
    {
        Assert.Equal("Use numbers only.", PhoneRules.Parse("0917abc0102").Error);
        Assert.Equal("That number is not complete.", PhoneRules.Parse("0917 555").Error);
        Assert.Equal("That is not a valid Philippine number.", PhoneRules.Parse("0100000000").Error);
    }

    [Fact]
    public void Sanitize_DropsWhatAPhoneNumberCannotHold_AndCapsTheLength()
    {
        Assert.Equal("0917 555 0102", PhoneRules.Sanitize("0917 555 0102abc"));
        Assert.Equal("+63 917", PhoneRules.Sanitize("+63 9#17"));
        Assert.Equal(PhoneRules.ContactMaxLength, PhoneRules.Sanitize(new string('1', 60)).Length);
        Assert.Equal("", PhoneRules.Sanitize(null));
    }

    // ---------- Searching ----------

    [Fact]
    public void SearchKey_IsTheSameForEveryWayOfWritingTheNumber()
    {
        var local = PhoneRules.SearchKey("0917 555 0102");
        Assert.Equal("9175550102", local);
        Assert.Equal(local, PhoneRules.SearchKey("+63 917 555 0102"));
        Assert.Equal(local, PhoneRules.SearchKey("09175550102"));
        Assert.Equal("", PhoneRules.SearchKey(null));
        Assert.Equal("63", PhoneRules.SearchKey("63"));   // too short to be a country code
    }

    // ---------- Emergency contact ----------

    [Theory]
    [InlineData("Maria Santos", "Maria Santos")]
    [InlineData("Maria Santos 0", "Maria Santos, 0")]
    [InlineData("Maria Santos 09175550102", "Maria Santos, 0917 555 0102")]
    [InlineData("Maria Santos, 0917 555 0102", "Maria Santos, 0917 555 0102")]
    [InlineData("Maria  Santos +639175550102", "Maria Santos, +63 917 555 0102")]
    [InlineData("0917 555 0102", "0917 555 0102")]
    [InlineData("Ma. Cristina De la Cruz 0917 555 0102", "Ma. Cristina De la Cruz, 0917 555 0102")]
    [InlineData("Maria#Santos 0917", "MariaSantos, 0917")]     // symbols are not part of a name
    public void EmergencyContact_IsFormattedAsItIsTyped(string typed, string shown) =>
        Assert.Equal(shown, EmergencyContactRules.FormatLive(typed));

    [Fact]
    public void EmergencyContact_NameIsLimited()
    {
        var shown = EmergencyContactRules.FormatLive(new string('a', 90));
        Assert.Equal(PhoneRules.NameMaxLength, shown.Length);
    }

    [Theory]
    [InlineData("Maria Santos 0917 555 0102", "Maria Santos, 0917 555 0102")]
    [InlineData("Maria Santos, 09175550102", "Maria Santos, 0917 555 0102")]
    [InlineData("O'Brien-Reyes (02) 8123 4567", "O'Brien-Reyes, (02) 8123 4567")]
    [InlineData("0917 555 0102", "0917 555 0102")]
    public void EmergencyContact_IsANameAndAStandardNumber(string typed, string expected)
    {
        var r = EmergencyContactRules.Parse(typed);
        Assert.True(r.Ok);
        Assert.Equal(expected, r.Value);
    }

    [Theory]
    [InlineData("Maria Santos")]                       // no number
    [InlineData("Maria Santos 0917 555")]              // not complete
    [InlineData("Maria Santos 0917 555 0102 9")]       // too long
    public void EmergencyContact_NeedsACompleteNumber(string typed) =>
        Assert.False(EmergencyContactRules.Parse(typed).Ok);

    [Fact]
    public void EmergencyContact_Empty_IsFine()
    {
        Assert.True(EmergencyContactRules.Parse("").Ok);
        Assert.Equal("", EmergencyContactRules.Parse("  ").Value);
    }
}
