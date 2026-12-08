using System.Windows;
using Nexabode.Data;
using Nexabode.Models;
using Nexabode.Services;

namespace Nexabode.Views;

// The rent control (RA 9653) question for the screens that change a rent without going through Edit stay. Like Edit stay,
// it only asks: the person can always continue, and what was acknowledged is returned as a note for the change history.
public static class RentControlUi
{
    // An edited rent charge. Compared with the rent agreed for the stay (a part-month charge is lower than that).
    // Returns false when the person chose not to continue. note is "" when there was nothing to warn about.
    public static bool AskForCharge(Window? owner, int chargeId, decimal oldAmount, decimal newAmount, out string note)
    {
        note = "";
        var rules = AppSettings.Load();
        if (!rules.RentControlWarningsOn || MoneyRounding.Round(newAmount) <= MoneyRounding.Round(oldAmount)) return true;

        using var db = AppDb.Create();
        var charge = ChargeActions.Load(db, chargeId);
        if (charge == null || charge.ChargeType != ChargeType.Rent) return true;

        var check = RentControlRules.CheckChargeIncrease(rules.RentControlWarningsOn, charge.Occupancy.AgreedRent,
                                                         oldAmount, newAmount, rules.RentIncreaseCapPercent, rules.RentCoverageLimit);
        if (check == null) return true;

        var ask = ConfirmActionDialog.YesNo(RentControlRules.IncreaseMessage(check, rules.RentIncreaseCapPercent),
                                            RentControlRules.IncreaseTitle, owner, "Continue");
        if (ask != MessageBoxResult.Yes) return false;
        note = RentControlRules.IncreaseNote(check);
        return true;
    }

    // An edited bed rent. Only asked when a tenant is staying in the bed now or has a move-in coming up.
    public static bool AskForBed(Window? owner, int bedId, decimal oldRate, decimal newRate, out string note)
    {
        note = "";
        var rules = AppSettings.Load();
        if (!rules.RentControlWarningsOn || MoneyRounding.Round(newRate) <= MoneyRounding.Round(oldRate)) return true;

        using var db = AppDb.Create();
        var hasStay = db.Occupancies.CurrentOrUpcoming().Any(o => o.BedId == bedId);
        var check = RentControlRules.CheckBedIncrease(rules.RentControlWarningsOn, hasStay, oldRate, newRate,
                                                      rules.RentIncreaseCapPercent, rules.RentCoverageLimit);
        if (check == null) return true;

        var ask = ConfirmActionDialog.YesNo(RentControlRules.BedIncreaseMessage(check, rules.RentIncreaseCapPercent),
                                            RentControlRules.IncreaseTitle, owner, "Continue");
        if (ask != MessageBoxResult.Yes) return false;
        note = RentControlRules.IncreaseNote(check);
        return true;
    }
}
