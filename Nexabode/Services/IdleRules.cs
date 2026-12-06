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

    // ---------- The PC's date or time was changed ----------
    // Dates drive everything here (what is overdue, which month is open, receipts, the sign-in lock), so when the date or
    // time of the computer is changed while someone is signed in, the session ends and they sign in again.
    //
    // It is found by comparing two clocks: the PC's date and time, and the computer's own timer, which counts real elapsed
    // time and cannot be set. Each second they pass the same amount of time. When they disagree by more than the
    // tolerance, the date or time was changed (or the computer slept, which is also a safe moment to sign in again).
    public const int ClockJumpToleranceSeconds = 60;

    public const string ClockChangedMessage =
        "The date or time on this computer was changed, so you were signed out for safety. Sign in again to continue.";

    public static bool ClockChanged(TimeSpan clockElapsed, TimeSpan realElapsed) =>
        Math.Abs((clockElapsed - realElapsed).TotalSeconds) > ClockJumpToleranceSeconds;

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
