namespace Nexabode.Services;

// The rules and wording for voiding and restoring charges, utility bills and payments.
// No database or screens in here, so it can be tested on its own.
//
// Void   = cancel it but keep it for the records. It stops counting in every total and can be brought back.
// Restore = bring a voided record back so it counts again.
// Charges, utility bills and payments are never deleted: they are the records of money, so they are voided and kept.
public static class RecordActionRules
{
    // Written in front of the reason on shares that were voided because their whole bill was voided,
    // so restoring the bill brings back exactly those shares (and not shares an earlier "Undo split" voided).
    public const string BillVoidedPrefix = "Bill voided: ";

    public static string? ReasonError(string? reason, string whatFor) =>
        ReasonRules.Error(reason, $"Enter a reason for {whatFor} (at least 3 letters or digits). It is saved in the change history.");

    // ---------- Charges ----------

    // hasAdjustments: a rent charge that has adjustment charges added to it (rent raised after it was paid). Voiding the
    // rent alone would leave its adjustments owed with no rent to belong to, so those are voided first.
    public static string? ChargeVoidBlocked(bool isVoided, bool hasPayments, bool hasAdjustments = false)
    {
        if (isVoided) return "This charge is already voided.";
        if (hasPayments)
            return "This charge cannot be voided because payments have been applied to it.\n\n" +
                   "Void those payments first (Payments page, Payment history), then void the charge.";
        if (hasAdjustments)
            return "This rent charge cannot be voided on its own because adjustment charges have been added to it " +
                   "(the rent was changed after it was billed).\n\n" +
                   "Void the adjustment charges first (Billing Charges, select the adjustment, then choose More and Void charge), " +
                   "then void the rent charge.";
        return null;
    }

    // For a charge that is not rent (rent has its own restore, which also recalculates the amount).
    public static string? ChargeRestoreBlocked(bool isVoided, bool isUtilityShare, bool billIsVoided, bool anotherActiveShare)
    {
        if (!isVoided) return "This charge is not voided, so there is nothing to restore.";
        if (isUtilityShare && billIsVoided)
            return "This is a share of a utility bill that is voided. Restore the bill on Utility Bills first " +
                   "(tick Show voided, select it, then choose More and Restore bill).";
        if (isUtilityShare && anotherActiveShare)
            return "This tenant already has an active share of this bill (the bill was split again after this share was voided), " +
                   "so this one cannot be restored.";
        return null;
    }

    public static string ChargeVoidNote(string description, decimal amount, string tenant, bool isRent, bool isUtility)
    {
        var note = $"This cancels the {description.ToLower()} of {Fmt.Peso(amount)} for {tenant}. " +
                   "It stays in the records (tick Show voided to see it) and no longer counts in any total. " +
                   "You can bring it back later with More, then Restore charge.";
        if (isRent) note += " A voided rent charge is not created again when you generate rent.";
        if (isUtility) note += " Other tenants' shares of this bill are not changed.";
        return note;
    }

    public static string ChargeRestoreNote(string description, decimal amount, string tenant, DateOnly due, bool dueIsPast) =>
        $"Restore the {description.ToLower()} of {Fmt.Peso(amount)} for {tenant}?\n\n" +
        $"It counts in the totals again and can be paid. It is due {Fmt.Date(due)}" +
        (dueIsPast ? ", which has already passed, so it will show as overdue. Edit the charge afterwards to change the due date." : ".") +
        " The change is recorded in the change history.";

    // ---------- Utility bills ----------

    public static string? BillVoidBlocked(bool isVoided, bool sharesHavePayments)
    {
        if (isVoided) return "This bill is already voided.";
        if (sharesHavePayments)
            return "This bill cannot be voided because payments have been applied to its shares.\n\n" +
                   "Void those payments on the Payments page first, then void the bill.";
        return null;
    }

    public static string? BillRestoreBlocked(bool isVoided) =>
        isVoided ? null : "This bill is not voided, so there is nothing to restore.";

    public static string BillVoidNote(string type, decimal total, string scope, int shares) =>
        $"This cancels the {type} bill of {Fmt.Peso(total)} ({scope}). It stays in the records (tick Show voided to see it) " +
        "and no longer counts in the totals." +
        (shares > 0 ? $" The {Fmt.Count(shares, "tenant share")} charged from it {(shares == 1 ? "is" : "are")} voided too." : "") +
        " You can bring it back later with More, then Restore bill." +
        " A voided bill still holds its place, so the same utility cannot be added again for that month and room until it is restored (or edit the bill that is there).";

    public static string BillRestoreNote(string type, decimal total, string scope, int shares) =>
        $"Restore the {type} bill of {Fmt.Peso(total)} ({scope})?\n\n" +
        (shares > 0
            ? $"The {Fmt.Count(shares, "tenant share")} that were voided with it come back, so the bill is split again as it was. " +
              "If tenants have moved in or out since, choose More, then Recalculate shares afterwards."
            : "It counts in the totals again.") +
        " The change is recorded in the change history.";

    // ---------- Payments ----------

    public static string? PaymentRestoreBlocked(bool isVoided, decimal amount, decimal unpaidTotal,
                                                bool fromDeposit, decimal depositHeld, bool refundRecordedBeforeUpdate)
    {
        if (!isVoided) return "This payment is not voided, so there is nothing to restore.";

        if (refundRecordedBeforeUpdate)
            return "This payment was voided with money given back to the tenant, before Nexabode could undo that refund automatically, " +
                   "so it cannot be restored. Record a new payment instead.";

        if (fromDeposit && amount > depositHeld)
            return $"This payment was made from the tenant's deposit, but only {Fmt.Peso(depositHeld)} of it is still held, " +
                   $"which is less than the {Fmt.Peso(amount)} payment. It cannot be restored.";

        if (unpaidTotal <= 0)
            return "The tenant has no unpaid charges now, so there is nothing for this payment to pay. " +
                   "Nexabode does not keep money that is not applied to a charge. Record a new payment when there is a charge to pay.";

        if (amount > unpaidTotal)
            return $"The tenant's unpaid charges now come to {Fmt.Peso(unpaidTotal)}, which is less than the {Fmt.Peso(amount)} payment, " +
                   "so it cannot be restored in full. Nexabode does not keep money that is not applied to a charge.";

        return null;
    }

    public static string PaymentRestoreNote(string tenant, string receiptNo, decimal amount, DateOnly date,
                                            IReadOnlyList<string> lines, bool fromDeposit, decimal refundToUndo) =>
        $"Restore receipt {receiptNo}: the {Fmt.Peso(amount)} payment of {tenant} dated {Fmt.Date(date)}?\n\n" +
        "It is applied to the oldest unpaid charges first, as it would be if recorded today:\n" +
        string.Join("\n", lines.Select(l => "- " + l)) +
        (fromDeposit ? "\n\nIt was paid from the tenant's deposit, so the amount is taken from the deposit again." : "") +
        (refundToUndo > 0 ? $"\n\nThe {Fmt.Peso(refundToUndo)} that was given back to the tenant when it was voided is no longer shown as refunded." : "") +
        "\n\nThe payment counts in the totals again. The change is recorded in the change history.";
}
