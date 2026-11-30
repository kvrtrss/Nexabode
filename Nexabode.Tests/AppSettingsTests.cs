using Nexabode.Services;
using Xunit;

public class AppSettingsTests
{
    [Fact]
    public void ANewSettingsFile_ChargesTheFullRentForPartialMonths() =>
        Assert.True(new AppSettings().FullRentForPartialMonths);
}
