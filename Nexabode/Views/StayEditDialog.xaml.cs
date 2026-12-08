using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Nexabode.Services;

namespace Nexabode.Views;

public partial class StayEditDialog : Window
{
    private readonly StayEdit _original;
    private readonly Func<StayEdit, string?> _hardCheck;
    private readonly Func<StayEdit, string?> _conflictText;
    private StayEdit? _result;
    private string? _acknowledged;   // the exact warning the exception box was ticked for
    private bool _ready;             // false while the form is being filled in, so that is not counted as choosing another bed

    private StayEditDialog(string title, string? note, List<BedChoice> beds, StayEdit current,
                           Func<StayEdit, string?> hardCheck, Func<StayEdit, string?> conflictText)
    {
        InitializeComponent();
        _original = current;
        _hardCheck = hardCheck;
        _conflictText = conflictText;

        Title = title;
        TitleText.Text = title;

        if (!string.IsNullOrWhiteSpace(note))
        {
            NoteText.Text = note;
            NoteText.Visibility = Visibility.Visible;
        }

        BedPicker.Fill(BedCombo, beds);
        BedCombo.SelectedItem = beds.FirstOrDefault(b => b.Id == current.BedId);
        MoveInPicker.SelectedDate = current.MoveIn.ToDateTime(TimeOnly.MinValue);

        if (current.MoveOut is DateOnly moveOut)
            MoveOutPicker.SelectedDate = moveOut.ToDateTime(TimeOnly.MinValue);
        OngoingCheck.IsChecked = current.MoveOut == null;
        MoveOutPicker.IsEnabled = current.MoveOut != null;

        RentBox.Text = current.Rent.ToString("0.##", CultureInfo.CurrentCulture);
        DepositBox.Text = current.Deposit == 0 ? "" : current.Deposit.ToString("0.##", CultureInfo.CurrentCulture);

        _ready = true;
    }

    // Like the move-in window: choosing another bed fills in that bed's price as the rent. It can still be changed by hand,
    // and the list shows each bed's price so the original price is always visible.
    private void BedCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || BedCombo.SelectedItem is not BedChoice bed) return;
        RentBox.Text = bed.Rate.ToString("0.##", CultureInfo.CurrentCulture);
    }

    // Returns the confirmed edit, or null if the administrator cancelled.
    // hardCheck: an error message that always blocks saving (or null).
    // conflictText: a description of overlapping stays (or null). Overlaps can be saved only as an explicit exception.
    public static StayEdit? Ask(Window? owner, string title, string? note, List<BedChoice> beds,
                                StayEdit current, Func<StayEdit, string?> hardCheck,
                                Func<StayEdit, string?> conflictText)
    {
        var dialog = new StayEditDialog(title, note, beds, current, hardCheck, conflictText);
        if (owner != null) dialog.Owner = owner;
        return dialog.ShowDialog() == true ? dialog._result : null;
    }

    private static bool TryMoney(string text, out decimal value) =>
        decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out value) && value >= 0;

    private void Fail(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

    private void Ongoing_Click(object sender, RoutedEventArgs e) =>
        MoveOutPicker.IsEnabled = OngoingCheck.IsChecked != true;

    private bool SameAsOriginal(StayEdit r) =>
        r.BedId == _original.BedId && r.MoveIn == _original.MoveIn && r.MoveOut == _original.MoveOut &&
        r.Rent == _original.Rent && r.Deposit == _original.Deposit;

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Visibility = Visibility.Collapsed;

        if (BedCombo.SelectedItem is not BedChoice bed) { Fail("Choose a bed."); return; }
        if (MoveInPicker.SelectedDate is not DateTime inDate) { Fail("Choose the move-in date."); return; }

        DateOnly? moveOut = null;
        if (OngoingCheck.IsChecked != true)
        {
            if (MoveOutPicker.SelectedDate is not DateTime outDate)
            {
                Fail("Choose the move-out date, or tick \"Ongoing stay\".");
                return;
            }
            moveOut = DateOnly.FromDateTime(outDate);
        }

        if (!TryMoney(RentBox.Text, out var rent)) { Fail("Enter the monthly rent as a number (e.g. 1500)."); return; }

        decimal deposit = 0;
        if (DepositBox.Text.Trim() != "" && !TryMoney(DepositBox.Text, out deposit))
        {
            Fail("Enter the deposit as a number, or leave it blank.");
            return;
        }

        var result = new StayEdit
        {
            BedId = bed.Id,
            MoveIn = DateOnly.FromDateTime(inDate),
            MoveOut = moveOut,
            Rent = MoneyRounding.Round(rent),
            Deposit = MoneyRounding.Round(deposit),
            Reason = ReasonBox.Text.Trim()
        };

        if (SameAsOriginal(result)) { Fail("Nothing was changed. Select Cancel to close this window."); return; }

        // Always blocked: a move-out before the move-in.
        if (!StayRules.IsValidRange(result.MoveIn, result.MoveOut))
        {
            Fail("The move-out date can't be before the move-in date.");
            return;
        }

        var hardError = _hardCheck(result);
        if (hardError != null) { Fail(hardError); return; }

        if (!ReasonRules.IsReal(result.Reason))
        {
            Fail("Enter a reason of at least 3 letters or digits for this change. It is saved in the change history.");
            return;
        }

        // Overlaps: warn, then require an explicit exception for exactly this warning.
        var conflicts = _conflictText(result);
        if (!string.IsNullOrEmpty(conflicts))
        {
            ConflictText.Text = conflicts;
            ConflictPanel.Visibility = Visibility.Visible;

            if (ExceptionCheck.IsChecked != true || _acknowledged != conflicts)
            {
                ExceptionCheck.IsChecked = false;
                _acknowledged = conflicts;
                Fail("These stays would overlap. Change the dates or the bed to avoid the clash. If the overlap is correct, " +
                     "tick the exception box, then select Save changes again.");
                return;
            }
            result.ConflictException = true;
        }
        else
        {
            ConflictPanel.Visibility = Visibility.Collapsed;
            ExceptionCheck.IsChecked = false;
            _acknowledged = null;
        }

        // Rent control (RA 9653) warnings. They only ask; the Owner or Staff can always continue. What was acknowledged
        // is added to the reason, so the change history shows it.
        if (!AskRentControl(result)) return;

        _result = result;
        DialogResult = true;
    }

    // False when the person chose not to continue after a rent control warning (the window stays open).
    private bool AskRentControl(StayEdit result)
    {
        var rules = AppSettings.Load();

        // A rent increase is only checked for a continuing tenant: the same stay on the same bed.
        if (result.BedId == _original.BedId)
        {
            var check = RentControlRules.CheckIncrease(rules.RentControlWarningsOn, _original.Rent, result.Rent,
                                                      rules.RentIncreaseCapPercent, rules.RentCoverageLimit);
            if (check != null)
            {
                var ask = ConfirmActionDialog.YesNo(RentControlRules.IncreaseMessage(check, rules.RentIncreaseCapPercent),
                                                    RentControlRules.IncreaseTitle, this, "Continue");
                if (ask != MessageBoxResult.Yes) return false;
                result.Reason += " " + RentControlRules.IncreaseNote(check);
            }
        }

        // The deposit is only checked when it was changed, so editing just the rent does not repeat an old warning.
        if (result.Deposit != _original.Deposit &&
            RentControlRules.DepositTooHigh(rules.RentControlWarningsOn, result.Deposit, result.Rent, rules.DepositMaxMonths,
                                            rules.RentCoverageLimit))
        {
            var ask = ConfirmActionDialog.YesNo(RentControlRules.DepositMessage(result.Deposit, result.Rent, rules.DepositMaxMonths),
                                                RentControlRules.DepositTitle(rules.DepositMaxMonths), this, "Continue");
            if (ask != MessageBoxResult.Yes) return false;
            result.Reason += " " + RentControlRules.DepositNote(result.Deposit, result.Rent, rules.DepositMaxMonths);
        }

        return true;
    }
}