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
}
