using System.Globalization;

namespace Nexabode.Services;

// The numbers behind a rent increase warning. Null from CheckIncrease means no warning.
public sealed record RentIncreaseCheck(decimal OldRent, decimal NewRent, decimal Increase, decimal Percent, decimal AllowedMax);

// Rent control (RA 9653) as warnings only. Nothing here blocks anyone: coverage depends on the unit and the year,
// so the Owner decides. No legal value is written in this file; every limit is passed in from AppSettings.
// Kept free of screens and database code so it can be tested on its own.
public static class RentControlRules
{
    // Sanity bounds for what the Owner types in Settings. These are not legal values.
    public const decimal MaxPercent = 100m;
    public const int MaxDepositMonths = 12;
    public const int FirstRatesYear = 2000;
    public const int LastRatesYear = 2100;

    private static decimal Money(decimal value) => MoneyRounding.Round(value);

    // ---------- Rent increase (continuing tenant) ----------

    // originalRent is the rent the stay had before this edit. Warns only when warnings are on, that rent is within the
    // coverage limit, and the new rent is higher than the allowed maximum. A lowered or unchanged rent never warns.
    public static RentIncreaseCheck? CheckIncrease(bool warningsOn, decimal originalRent, decimal newRent,
                                                   decimal capPercent, decimal coverageLimit)
    {
        if (!warningsOn) return null;

        var oldRent = Money(originalRent);
        var rent = Money(newRent);
        if (oldRent <= 0 || oldRent > coverageLimit) return null;

        var allowedMax = Money(oldRent * (1 + capPercent / 100m));
        if (rent <= allowedMax) return null;

        var increase = rent - oldRent;
        var percent = Money(increase / oldRent * 100m);
        return new RentIncreaseCheck(oldRent, rent, increase, percent, allowedMax);
    }

    // A rent charge being edited (Rent Billing, Billing Charges). The charge may be a part month, so it is compared with
    // the rent agreed for the stay, not with the old amount alone. Warns only when the amount is being raised AND the
    // new amount is above the allowed maximum of the agreed rent. Lowering or keeping the amount never warns.
    public static RentIncreaseCheck? CheckChargeIncrease(bool warningsOn, decimal agreedRent, decimal oldAmount, decimal newAmount,
                                                         decimal capPercent, decimal coverageLimit)
    {
        if (Money(newAmount) <= Money(oldAmount)) return null;
        return CheckIncrease(warningsOn, agreedRent, newAmount, capPercent, coverageLimit);
    }

    // A bed's own monthly rent being edited. Only checked when a tenant is staying in the bed.
    public static RentIncreaseCheck? CheckBedIncrease(bool warningsOn, bool bedHasStay, decimal oldRate, decimal newRate,
                                                      decimal capPercent, decimal coverageLimit) =>
        bedHasStay ? CheckIncrease(warningsOn, oldRate, newRate, capPercent, coverageLimit) : null;

    // ---------- Deposit ----------

    public static decimal DepositLimit(decimal rent, int maxMonths) => Money(rent) * maxMonths;

    // Warns only for a unit the law covers: the rent must be at or below the coverage limit set in Settings (the same
    // limit the rent increase warning uses). A dearer unit is not covered, so its deposit is not limited here.
    public static bool DepositTooHigh(bool warningsOn, decimal deposit, decimal rent, int maxMonths, decimal coverageLimit) =>
        warningsOn && Money(rent) <= coverageLimit && Money(deposit) > DepositLimit(rent, maxMonths);

    // ---------- Move in reminder ----------

    // A quiet line under the rent on the Move in form. The rent of a new tenant is not capped, so this is not a warning:
    // it only tells the owner that later increases for this tenant will be limited. Null (show nothing) when warnings
    // are off, the rent is not a number above zero, or the unit is above the coverage limit.
    public static string? MoveInHint(bool warningsOn, decimal rent, decimal capPercent, decimal coverageLimit)
    {
        if (!warningsOn) return null;
        var r = Money(rent);
        if (r <= 0 || r > coverageLimit) return null;
        return $"Within rent control coverage (rent up to {Fmt.Peso(coverageLimit)}). Later increases for this tenant " +
               $"are limited to {Percent(capPercent)}% under the current setting. This is a reminder only.";
    }

    // ---------- Settings ----------

    // The first problem with the values typed in Settings, or null when all are fine.
    public static string? SettingsError(decimal capPercent, decimal coverageLimit, int depositMonths, int ratesYear)
    {
        if (capPercent < 0 || capPercent > MaxPercent) return "The rent increase cap must be from 0 to 100 percent.";
        if (coverageLimit <= 0) return "The rent limit must be more than 0.";
        if (depositMonths < 0 || depositMonths > MaxDepositMonths) return "The deposit limit must be from 0 to 12 months.";
        if (ratesYear < FirstRatesYear || ratesYear > LastRatesYear)
            return $"Enter the year as a number from {FirstRatesYear} to {LastRatesYear}.";
        return null;
    }

    // True when the saved rates were set for an earlier year than the current one.
    public static bool RatesOutdated(bool warningsOn, int currentYear, int ratesYear) =>
        warningsOn && currentYear > ratesYear;

    public static string OutdatedText(int ratesYear) =>
        $"Rent control rates were last set for {ratesYear}. Check for this year's resolution.";

    // ---------- Wording ----------

    private static string Percent(decimal value) => value.ToString("0.##", CultureInfo.CurrentCulture);

    private static string MonthsOf(int months) => months == 1 ? "1 month's" : $"{months} months'";

    public static string IncreaseMessage(RentIncreaseCheck c, decimal capPercent) =>
        $"The new rent ({Fmt.Peso(c.NewRent)}) is higher than the rent now agreed ({Fmt.Peso(c.OldRent)}).\n\n" +
        $"Increase: {Fmt.Peso(c.Increase)} ({Percent(c.Percent)}%)\n" +
        $"Highest rent allowed under the current setting ({Percent(capPercent)}%): {Fmt.Peso(c.AllowedMax)}\n\n" +
        "For a unit covered by the Rent Control Act (RA 9653), the rent of a continuing tenant may not be raised above the limit set by government resolution. " +
        "This applies to covered units only. The Owner decides whether it applies here.\n\n" +
        "Continue with this rent?";

    public static string BedIncreaseMessage(RentIncreaseCheck c, decimal capPercent) =>
        $"The new rent for this bed ({Fmt.Peso(c.NewRent)}) is higher than its rent now ({Fmt.Peso(c.OldRent)}).\n\n" +
        $"Increase: {Fmt.Peso(c.Increase)} ({Percent(c.Percent)}%)\n" +
        $"Highest rent allowed under the current setting ({Percent(capPercent)}%): {Fmt.Peso(c.AllowedMax)}\n\n" +
        "A tenant is staying in this bed. Saving does not change the rent they agreed to; the new rent applies to future move-ins. " +
        "For a unit covered by the Rent Control Act (RA 9653), the rent of a continuing tenant may not be raised above the limit set by government resolution. " +
        "The Owner decides whether it applies here.\n\n" +
        "Continue with this rent?";

    public const string IncreaseTitle = "Rent increase above the limit";

    public static string IncreaseNote(RentIncreaseCheck c) =>
        $"Rent control warning acknowledged: rent {Fmt.Peso(c.OldRent)} to {Fmt.Peso(c.NewRent)} (+{Percent(c.Percent)}%), highest allowed {Fmt.Peso(c.AllowedMax)}.";

    public static string DepositTitle(int maxMonths) => $"Deposit above {MonthsOf(maxMonths)} rent";

    public static string DepositMessage(decimal deposit, decimal rent, int maxMonths) =>
        $"The deposit ({Fmt.Peso(Money(deposit))}) is more than {MonthsOf(maxMonths)} rent ({Fmt.Peso(DepositLimit(rent, maxMonths))}).\n\n" +
        $"For a residential unit covered by the Rent Control Act (RA 9653, Section 7), a landlord may not demand more than {MonthsOf(maxMonths)} deposit. " +
        "Boarding houses, rooms and bedspaces are covered when the monthly rent is within the limit set for the year.\n\n" +
        "Continue with this amount?";

    public static string DepositNote(decimal deposit, decimal rent, int maxMonths) =>
        $"Deposit warning acknowledged: deposit {Fmt.Peso(Money(deposit))}, highest allowed {Fmt.Peso(DepositLimit(rent, maxMonths))}.";
}
