namespace Nexabode.Services;

// Wording and checks for stays of the same tenant that overlap. No database or screens in here, so it can be tested on its own.
public static class StayOverlapRules
{
    // Two stays of the same tenant on the same bed with the same dates: almost certainly one stay entered twice.
    public static bool IsDuplicate(string bedA, DateOnly moveInA, DateOnly? moveOutA,
                                   string bedB, DateOnly moveInB, DateOnly? moveOutB) =>
        bedA == bedB && moveInA == moveInB && moveOutA == moveOutB;

    // The red "Check" line on a tenant whose stays overlap.
    public static string OverlapWarning(bool hasExactDuplicate, bool isOwner)
    {
        if (hasExactDuplicate)
            return isOwner
                ? "Two of this tenant's stays are exactly the same (same bed and dates), so one is probably a duplicate. " +
                  "Use Cancel this stay under Stay history to cancel the extra one."
                : "Two of this tenant's stays are exactly the same (same bed and dates), so one is probably a duplicate. " +
                  "Ask an Owner to cancel the extra one.";

        return isOwner
            ? "Two of this tenant's stays overlap. Use Edit this stay under Stay history to correct the dates, " +
              "or Cancel this stay if one was entered by mistake."
            : "Two of this tenant's stays overlap. Use Edit this stay under Stay history to correct the dates, " +
              "or ask an Owner to cancel one that was entered by mistake.";
    }

    // Move in: the question shown when the tenant already has a stay on some of the same days. 'described' is
    // StayConflicts.Describe for those stays.
    public static string MoveInWarning(string described) =>
        "This move-in would give the tenant more than one stay record on the same days.\n\n" + described +
        "\n\nIf the tenant moved out by mistake, select Back and use Edit this stay under Stay history to fix the move-out date instead. " +
        "Move in anyway?";

    // Shown in the move-in window when the warning was not accepted, so the window stays open for a correction.
    public const string MoveInNotAccepted =
        "Move-in not saved yet. Change the dates, or select Move in again and choose Move in anyway to keep both stays.";
}
