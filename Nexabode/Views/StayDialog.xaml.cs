using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Nexabode.Services;

namespace Nexabode.Views;

public class MoveInResult
{
    public int BedId { get; set; }
    public DateOnly Date { get; set; }
    public decimal Rent { get; set; }
    public DateOnly? MoveOut { get; set; }
    public decimal Deposit { get; set; }
}

public partial class StayDialog : Window
{
    private readonly bool _isMoveIn;
    private Func<MoveInResult, string?>? _validateIn;
    private MoveInResult? _inResult;
    private DateOnly? _outResult;
    private DateOnly _min, _max;
    private readonly AppSettings _rules = AppSettings.Load();   // for the rent control reminder under the rent

    private StayDialog(bool isMoveIn, string title, string okText, string? note)
    {
        InitializeComponent();
        _isMoveIn = isMoveIn;
        Title = title;
        TitleText.Text = title;
        OkButton.Content = okText;

        RequiredNote.Visibility = isMoveIn ? Visibility.Visible : Visibility.Collapsed;   // only the move-in form marks required fields
        MoveInPanel.Visibility = isMoveIn ? Visibility.Visible : Visibility.Collapsed;
        MoveOutPanel.Visibility = isMoveIn ? Visibility.Collapsed : Visibility.Visible;

        if (!string.IsNullOrWhiteSpace(note))
        {
            NoteText.Text = note;
            NoteText.Visibility = Visibility.Visible;
        }

        // Picking a bed fills in that bed's usual rent (the user can still change it).
        BedCombo.SelectionChanged += (_, _) =>
        {
            if (BedCombo.SelectedItem is BedChoice bed)
                RentBox.Text = bed.Rate.ToString("0.##", CultureInfo.CurrentCulture);
        };

        RentBox.TextChanged += (_, _) => UpdateCoverageHint();
    }

    // The rent control reminder: shown while the typed rent is within the coverage limit, hidden otherwise.
    private void UpdateCoverageHint()
    {
        if (!_isMoveIn) return;
        var hint = TryMoney(RentBox.Text, out var rent)
            ? RentControlRules.MoveInHint(_rules.RentControlWarningsOn, rent, _rules.RentIncreaseCapPercent, _rules.RentCoverageLimit)
            : null;
        CoverageHint.Text = hint ?? "";
        CoverageHint.Visibility = hint == null ? Visibility.Collapsed : Visibility.Visible;
    }

    public static MoveInResult? AskMoveIn(Window? owner, string tenantName, List<BedChoice> beds,
                                          Func<MoveInResult, string?>? validate)
    {
        var dialog = new StayDialog(true, $"Move in: {tenantName}", "Move in", null)
        {
            _validateIn = validate
        };
        BedPicker.Fill(dialog.BedCombo, beds);
        dialog.BedCombo.SelectedItem = beds.FirstOrDefault(b => b.IsFree) ?? beds.FirstOrDefault();   // a free bed first, else the first one
        dialog.MoveInDate.SelectedDate = DateTime.Today;
        if (owner != null) dialog.Owner = owner;
        return dialog.ShowDialog() == true ? dialog._inResult : null;
    }

    public static DateOnly? AskMoveOut(Window? owner, string tenantName, DateOnly min, DateOnly max, string? note)
    {
        var dialog = new StayDialog(false, $"Move out: {tenantName}", "Move out", note)
        {
            _min = min,
            _max = max
        };
        var today = DateOnly.FromDateTime(DateTime.Today);
        var start = today < min ? min : today > max ? max : today;
        dialog.MoveOutDate.SelectedDate = start.ToDateTime(TimeOnly.MinValue);
        if (owner != null) dialog.Owner = owner;
        return dialog.ShowDialog() == true ? dialog._outResult : null;
    }

    private static bool TryMoney(string text, out decimal value) =>
        decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out value) && value >= 0;

    private void Fail(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

    // The move-out date is only used when the stay is not ongoing.
    private void Ongoing_Click(object sender, RoutedEventArgs e) =>
        NewMoveOutDate.IsEnabled = OngoingCheck.IsChecked != true;

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (_isMoveIn)
        {
            if (BedCombo.SelectedItem is not BedChoice bed) { Fail("Choose a bed."); return; }
            if (MoveInDate.SelectedDate is not DateTime date) { Fail("Choose the move-in date."); return; }
            if (!TryMoney(RentBox.Text, out var rent)) { Fail("Enter the monthly rent as a number."); return; }
            DateOnly? moveOut = null;
            if (OngoingCheck.IsChecked != true)
            {
                if (NewMoveOutDate.SelectedDate is not DateTime outDate)
                {
                    Fail("Choose the move-out date, or tick \"Ongoing stay\".");
                    return;
                }
                moveOut = DateOnly.FromDateTime(outDate);
            }
            if (!StayRules.IsValidRange(DateOnly.FromDateTime(date), moveOut))
            {
                Fail("The move-out date cannot be before the move-in date.");
                return;
            }

            // The deposit has to be filled in. Enter 0 for a tenant who is not paying one, so it is always a choice
            // and never forgotten. (No law requires a deposit, and none requires a particular amount.)
            if (!TryMoney(DepositBox.Text, out var deposit))
            {
                Fail("Enter the deposit as a number. Enter 0 if the tenant is not paying one.");
                return;
            }

            // The Rent Control Act (RA 9653, Section 7) limits the deposit for a residential unit it covers. The number of
            // months is a setting, because it can change. Ask before going over it; the owner may know it does not apply.
            var rules = AppSettings.Load();
            if (RentControlRules.DepositTooHigh(rules.RentControlWarningsOn, deposit, rent, rules.DepositMaxMonths,
                                                rules.RentCoverageLimit))
            {
                var ask = ConfirmActionDialog.YesNo(
                    RentControlRules.DepositMessage(deposit, rent, rules.DepositMaxMonths),
                    RentControlRules.DepositTitle(rules.DepositMaxMonths), confirmText: "Continue");
                if (ask != MessageBoxResult.Yes) return;
            }

            var result = new MoveInResult
            {
                BedId = bed.Id,
                Date = DateOnly.FromDateTime(date),
                MoveOut = moveOut,
                Rent = MoneyRounding.Round(rent),
                Deposit = MoneyRounding.Round(deposit)
            };

            var error = _validateIn?.Invoke(result);
            if (error != null) { Fail(error); return; }

            _inResult = result;
        }
        else
        {
            if (MoveOutDate.SelectedDate is not DateTime date) { Fail("Choose the move-out date."); return; }

            var chosen = DateOnly.FromDateTime(date);
            if (chosen < _min) { Fail($"The move-out date can't be before the move-in date ({Fmt.Date(_min)})."); return; }
            if (chosen > _max) { Fail($"The move-out date can't be after {Fmt.Date(_max)}."); return; }

            _outResult = chosen;
        }

        DialogResult = true;
    }
}