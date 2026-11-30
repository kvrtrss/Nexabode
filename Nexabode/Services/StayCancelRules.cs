namespace Nexabode.Services;

// The rules and wording for cancelling a stay. Stays are never deleted: a stay that was entered by mistake (a duplicate,
// the wrong tenant, the wrong bed) is cancelled. A cancelled stay is kept with all its records, but it is treated as if
// it never held a bed: it no longer shows as an occupant, causes no clash and gets no rent. No database or screens in here.
//
// It can only be cancelled when nothing active is left on it, so no money is hidden by cancelling:
// every charge must already be voided (a charge with a payment needs the payment voided first),
// and no deposit may be recorded on it.
public static class StayCancelRules
{
    // Null when the stay may be cancelled. Otherwise the reason it may not, written for the person.
    public static string? BlockedReason(bool hasActiveCharges, decimal deposit)
    {
        if (hasActiveCharges)
            return "This stay still has active charges, so it cannot be cancelled yet.\n\n" +
                   "Void them first in Billing Charges (a charge that already has a payment needs that payment " +
                   "voided first), then use Cancel this stay again.";

        if (deposit > 0)
            return $"This stay has a deposit of {Fmt.Peso(deposit)} recorded, and cancelling the stay would hide " +
                   "that record.\n\n" +
                   "If the deposit was never collected, set it to zero with Edit this stay (the change is recorded in the change history). " +
                   "If it was collected, refund it first, or keep the stay and end it with a move-out date.";

        return null;
    }

    public static string? ReasonError(string? reason) =>
        ReasonRules.Error(reason, "Enter a reason for cancelling this stay (at least 3 letters or digits). It is saved in the change history.");

    // Shown in the window that asks for the reason.
    public static string FormNote(string tenant, string staySummary) =>
        $"Cancel this stay of {tenant}?\n\n{staySummary}\n\n" +
        "The stay is not deleted. It stays in Stay history marked as Cancelled, with everything recorded on it, and " +
        "the change is kept in the change history. It no longer holds the bed, causes no clash and is not billed again. " +
        "This cannot be undone from the app.";

    public static string PasswordNote(string tenant) =>
        $"Enter your password to cancel this stay of {tenant}. This cannot be undone.";

    // The grey line under a cancelled stay in Stay history.
    public static string HistoryLine(DateOnly? cancelledOn, string? reason)
    {
        var when = cancelledOn is DateOnly d ? $" on {Fmt.Date(d)}" : "";
        return string.IsNullOrWhiteSpace(reason) ? $"Cancelled{when}" : $"Cancelled{when}: {reason.Trim()}";
    }
}
