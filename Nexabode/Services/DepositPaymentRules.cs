namespace Nexabode.Services;

// Paying from a tenant's deposit as one of the payment methods. No database or screens in here, so it can be tested on its own.
//
// The deposit a tenant has is tracked (DepositService). Choosing "Deposit" as the method only works when the tenant holds
// enough deposit, and it can never give change: a deposit payment is exactly what is applied to the charges.
public static class DepositPaymentRules
{
    public const string Method = "Deposit";

    public static bool IsDepositMethod(string? method) =>
        string.Equals(method?.Trim(), Method, StringComparison.OrdinalIgnoreCase);

    // The short line shown under the method box once Deposit is chosen.
    public static string HeldText(decimal held) => held <= 0 ? "No deposit held." : $"Deposit held: {Fmt.Peso(held)}";

    // Null when the payment may go ahead. 'applied' is what the charges would take; 'change' is what is left over.
    public static string? BlockedReason(decimal held, decimal amount, decimal change, decimal applied)
    {
        if (held <= 0) return "This tenant has no deposit to pay with. Choose another method.";
        if (amount > held) return $"Only {Fmt.Peso(held)} of deposit is held. Enter that or less.";
        if (change > 0) return $"A deposit payment cannot give change. The most that can be paid for this is {Fmt.Peso(applied)}.";
        return null;
    }

    public static string ConfirmText(string tenant, decimal held, decimal amount, int charges, string purpose) =>
        $"Pay from {tenant}'s deposit?\n\n" +
        $"Deposit held:   {Fmt.Peso(held)}\n" +
        $"Paid from it, to {Fmt.Count(charges, "charge")}:   {Fmt.Peso(amount)}\n" +
        $"Deposit left:   {Fmt.Peso(held - amount)}\n" +
        $"\nPaying for: {purpose}\n\nA recorded payment can be voided later, which puts the money back into the deposit.";
}
