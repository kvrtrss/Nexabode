using System.Globalization;

namespace Nexabode.Services;

// The one rule for rounding money in Nexabode.
//
//   Round to 2 decimal places (centavos), and when the value is exactly halfway between two centavos
//   (for example 0.125), round to the EVEN centavo (0.12; 0.135 becomes 0.14). This is "banker's rounding"
//   (round half to even, IEEE 754 / MidpointRounding.ToEven).
//
// Why: rounding every half up pushes totals slightly upward over many charges; round half to even does not.
//
// Use MoneyRounding.Round for every peso amount that is calculated or typed in (prorated rent, bill totals,
// payments, deposits, refunds). Do not call Math.Round on money directly, and do not pick a different
// MidpointRounding mode, so the whole app agrees. Percentages shown on screen are not money and are not covered.
//
// Kept free of screens and database code, so it can be tested on its own.
public static class MoneyRounding
{
    public const int Decimals = 2;
    public const MidpointRounding Mode = MidpointRounding.ToEven;

    public static decimal Round(decimal value) => Math.Round(value, Decimals, Mode);
}
