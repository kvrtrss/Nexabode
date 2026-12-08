using System.IO;
using System.Text.Json;
using Nexabode.Data;

namespace Nexabode.Services;

public class AppSettings
{
    public bool DarkMode { get; set; }
    public string HouseName { get; set; } = "";
    public string HouseAddress { get; set; } = "";
    public string LastBackup { get; set; } = "";
    public DateTime? LastBackupAt { get; set; }
    public bool FullRentForPartialMonths { get; set; } = true;   // true = a partial month is charged the full monthly rent; false = billed by days
    public int SettingsVersion { get; set; }   // which defaults this file already got (see Load)
    public string? ThemeChoice { get; set; }   // "System" (follow Windows), "Light" or "Dark". Not set yet = follow Windows.
    public int RentDueDay { get; set; } = RentDueRules.DefaultDueDay;   // the usual day of the month rent is due
    public int ReminderLeadDays { get; set; } = 3;       // how many days ahead notifications warn about due dates
    public int IdleTimeoutMinutes { get; set; } = IdleRules.DefaultMinutes;   // signed out after this many minutes untouched; 0 = never
    public bool HideSecondOwnerTip { get; set; }          // the Owner chose "Not needed" for the second-Owner suggestion
    public bool DesktopRemindersOn { get; set; }          // a daily Windows pop-up, even when Nexabode is closed
    public string DesktopReminderTime { get; set; } = "09:00";   // 24-hour "HH:mm"
    public string DesktopReminderLastShown { get; set; } = "";   // "yyyy-MM-dd" of the last pop-up, so a day gets one
    public List<string> ReadNoticeKeys { get; set; } = new();   // notifications marked as read (a changed situation gets a new key)

    // Rent control (RA 9653). These are warnings only and nothing is blocked. The limits are set by government
    // resolution and change yearly, so they live here and the Owner updates them. Defaults are for 2026.
    public bool RentControlWarningsOn { get; set; } = true;       // false = no rent control warnings at all
    public decimal RentIncreaseCapPercent { get; set; } = 1.0m;   // the most a continuing tenant's rent may rise, in percent
    public decimal RentCoverageLimit { get; set; } = 10000m;      // warnings apply when the monthly rent is at or below this
    public int DepositMaxMonths { get; set; } = 2;                // the most deposit, in months of rent, before a warning
    public int RentControlRatesYear { get; set; } = 2026;         // the year these values were set for

    // Raised whenever a default changes on purpose, so a settings file saved by an older version is brought along once.
    //   1 = partial months are charged the full monthly rent (before, they were billed by days)
    private const int CurrentVersion = 1;

    private static string FilePath => Path.Combine(DatabaseKeyProvider.AppFolder, "settings.json");

    public static AppSettings Load()
    {
        var settings = new AppSettings();
        var existed = false;
        try
        {
            if (File.Exists(FilePath))
            {
                settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new();
                existed = true;
            }
        }
        catch { settings = new(); /* a damaged settings file just falls back to defaults */ }

        // A file saved before version 1 has the old choice (by days) stored in it, so the new default would never show.
        // Switch it once; after that the person's own choice in the Generate rent window is kept.
        if (settings.SettingsVersion < CurrentVersion)
        {
            settings.FullRentForPartialMonths = true;
            settings.SettingsVersion = CurrentVersion;
            if (existed) settings.Save();
        }
        return settings;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(DatabaseKeyProvider.AppFolder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch { /* not critical */ }
    }

    // Changes one setting without touching the others.
    public static void Update(Action<AppSettings> change)
    {
        var settings = Load();
        change(settings);
        settings.Save();
    }

}