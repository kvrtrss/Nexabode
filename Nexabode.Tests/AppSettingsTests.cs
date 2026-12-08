using System.Text.Json;
using Nexabode.Services;
using Xunit;

public class AppSettingsTests
{
    [Fact]
    public void ANewSettingsFile_ChargesTheFullRentForPartialMonths() =>
        Assert.True(new AppSettings().FullRentForPartialMonths);

    // ---------- Rent control ----------

    [Fact]
    public void ANewSettingsFile_HasTheRentControlDefaultsFor2026()
    {
        var settings = new AppSettings();
        Assert.True(settings.RentControlWarningsOn);
        Assert.Equal(1.0m, settings.RentIncreaseCapPercent);
        Assert.Equal(10000m, settings.RentCoverageLimit);
        Assert.Equal(2, settings.DepositMaxMonths);
        Assert.Equal(2026, settings.RentControlRatesYear);
    }

    [Fact]
    public void AnOlderSettingsFile_WithoutTheRentControlFields_GetsTheDefaults_AndKeepsItsOwnValues()
    {
        var older = "{\"DarkMode\":true,\"HouseName\":\"Sunrise\",\"RentDueDay\":5,\"SettingsVersion\":1}";
        var settings = JsonSerializer.Deserialize<AppSettings>(older)!;

        Assert.True(settings.DarkMode);
        Assert.Equal("Sunrise", settings.HouseName);
        Assert.Equal(5, settings.RentDueDay);
        Assert.True(settings.RentControlWarningsOn);
        Assert.Equal(1.0m, settings.RentIncreaseCapPercent);
        Assert.Equal(10000m, settings.RentCoverageLimit);
        Assert.Equal(2, settings.DepositMaxMonths);
        Assert.Equal(2026, settings.RentControlRatesYear);
    }

    [Fact]
    public void TheRentControlValues_SurviveSavingAndLoading()
    {
        var saved = new AppSettings
        {
            RentControlWarningsOn = false,
            RentIncreaseCapPercent = 2.3m,
            RentCoverageLimit = 12500.50m,
            DepositMaxMonths = 3,
            RentControlRatesYear = 2027
        };
        var loaded = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(saved))!;

        Assert.False(loaded.RentControlWarningsOn);
        Assert.Equal(2.3m, loaded.RentIncreaseCapPercent);
        Assert.Equal(12500.50m, loaded.RentCoverageLimit);
        Assert.Equal(3, loaded.DepositMaxMonths);
        Assert.Equal(2027, loaded.RentControlRatesYear);
    }
}
