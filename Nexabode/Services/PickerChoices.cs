namespace Nexabode.Services;

// The fixed lists behind the drop-down boxes. A drop-down is for picking, not typing, so every list lives here once
// and each window that shows it reads from here. No database or screens in here, so it can be tested on its own.

// How a payment was made.
public static class PaymentMethods
{
    // Shown in the Edit payment list for a payment that has no method on record.
    public const string NotSpecified = "Not specified";

    // The methods that can be chosen when editing a payment. "Deposit" is left out on purpose: a payment is either paid
    // from the tenant's deposit when it is recorded or it is not, and editing the method cannot change that.
    public static readonly string[] Standard = { "Cash", "GCash", "Bank transfer", "Other" };

    // Record payment: the standard methods, plus Deposit (paying from the tenant's held deposit).
    public static string[] ForRecording => new[] { "Cash", "GCash", "Bank transfer", DepositPaymentRules.Method, "Other" };

    // Edit payment: the list for one payment.
    //  - A payment made from the deposit keeps its method; it can't be turned into a cash payment or the other way round.
    //  - A payment whose method is not in the list (typed in by an older version) keeps it as a choice, so opening the
    //    window and saving does not quietly change it to Cash.
    //  - A payment with no method shows "Not specified" for the same reason.
    public static string[] ForEditing(string? current, bool fromDeposit)
    {
        var text = current?.Trim() ?? "";
        if (fromDeposit) return new[] { text.Length == 0 ? DepositPaymentRules.Method : text };

        var list = Standard.ToList();
        if (text.Length == 0) list.Insert(0, NotSpecified);
        else if (!list.Any(m => m.Equals(text, StringComparison.OrdinalIgnoreCase))) list.Insert(0, text);
        return list.ToArray();
    }

    // The method to save for the choice made in the Edit payment list ("" for no method).
    public static string FromChoice(string? choice)
    {
        var text = choice?.Trim() ?? "";
        return text == NotSpecified ? "" : text;
    }
}

// The kinds of utility bill.
public static class UtilityTypes
{
    public static readonly string[] Standard = { "Electricity", "Water", "Internet", "Other" };

    // Edit bill: the standard kinds, plus the bill's own kind when it is not one of them (a bill saved by an older
    // version, when the kind could be typed), so editing the bill does not change its kind by accident.
    public static string[] ForEditing(string? current)
    {
        var text = current?.Trim() ?? "";
        var list = Standard.ToList();
        if (text.Length > 0 && !list.Any(t => t.Equals(text, StringComparison.OrdinalIgnoreCase))) list.Insert(0, text);
        return list.ToArray();
    }
}
