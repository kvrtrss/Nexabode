namespace Nexabode.Services;

// How long Nexabode may sit untouched before it signs the person out. Kept free of screens, so it can be tested on its own.
public static class IdleRules
{
    public const int DefaultMinutes = 5;       // a good balance for a front desk: short enough to protect records, long enough not to nag
    public const int WarningSeconds = 30;      // a warning shows for this long before the sign-out

    // The choices offered in Settings. 0 means "never sign me out".
    public static readonly int[] Choices = { 2, 5, 10, 15, 30, 0 };

    // A settings file could hold any number (edited by hand, or from a later version): anything that is not a choice is the default.
    public static int Normalize(int minutes) => Array.IndexOf(Choices, minutes) >= 0 ? minutes : DefaultMinutes;

    public static string Label(int minutes) => minutes <= 0 ? "Never (not recommended)" : $"After {minutes} minutes of no activity";

    // True once the app has been untouched for the whole time. 0 minutes means the feature is off.
    public static bool IsExpired(TimeSpan idle, int minutes) => minutes > 0 && idle >= TimeSpan.FromMinutes(minutes);

    // Whole seconds left before the sign-out, once the warning period has begun. Null while there is no need to warn.
    public static int? WarningSecondsLeft(TimeSpan idle, int minutes)
    {
        if (minutes <= 0) return null;
        var left = TimeSpan.FromMinutes(minutes) - idle;
        if (left <= TimeSpan.Zero || left > TimeSpan.FromSeconds(WarningSeconds)) return null;
        return (int)Math.Ceiling(left.TotalSeconds);
    }
}
