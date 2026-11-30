using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Nexabode.Services;

namespace Nexabode.Controls;

// The month chooser of Billing Charges, Rent Billing and Utility Bills: previous / next arrows, a month list and a
// year list. Any year in the range can be chosen, so billing can be looked at (or prepared) for years back and ahead.
public partial class MonthPicker : UserControl
{
    private int _minYear;
    private int _maxYear;
    private bool _busy;          // true while this control sets its own lists, so that is not counted as a change
    private bool _initialized;

    // Raised whenever the chosen month changes (by the arrows, the month list or the year list).
    public event EventHandler? MonthChanged;

    public MonthPicker() => InitializeComponent();

    // The first day of the chosen month, or null before Initialize.
    public DateOnly? SelectedMonth =>
        _initialized && MonthBox.SelectedIndex >= 0 && YearBox.SelectedItem is int year
            ? new DateOnly(year, MonthBox.SelectedIndex + 1, 1)
            : null;

    // "November 2026", for messages.
    public string? DisplayText => SelectedMonth?.ToString("MMMM yyyy", CultureInfo.CurrentCulture);

    // Fills the lists and chooses a month. Raises MonthChanged once.
    public void Initialize(DateOnly month)
    {
        var (min, max) = BillingHelpers.YearRange();
        _minYear = Math.Min(min, month.Year);
        _maxYear = Math.Max(max, month.Year);

        _busy = true;
        MonthBox.ItemsSource = CultureInfo.CurrentCulture.DateTimeFormat.MonthNames.Take(12).ToList();
        YearBox.ItemsSource = Enumerable.Range(_minYear, _maxYear - _minYear + 1).ToList();
        MonthBox.SelectedIndex = month.Month - 1;
        YearBox.SelectedItem = month.Year;
        _busy = false;

        _initialized = true;
        UpdateArrows();
        MonthChanged?.Invoke(this, EventArgs.Empty);
    }

    // Moves to another month (for example from a link in another page).
    public void SelectMonth(DateOnly month)
    {
        if (!_initialized || month.Year < _minYear || month.Year > _maxYear) return;
        if (SelectedMonth == new DateOnly(month.Year, month.Month, 1)) return;
        Set(month);
    }

    private void Set(DateOnly month)
    {
        _busy = true;
        MonthBox.SelectedIndex = month.Month - 1;
        YearBox.SelectedItem = month.Year;
        _busy = false;

        UpdateArrows();
        MonthChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Step(int direction)
    {
        if (SelectedMonth is not DateOnly current) return;
        var target = current.AddMonths(direction);
        if (target.Year < _minYear || target.Year > _maxYear) return;
        Set(target);
    }

    private void Prev_Click(object sender, RoutedEventArgs e) => Step(-1);

    private void Next_Click(object sender, RoutedEventArgs e) => Step(1);

    private void Box_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_busy || !_initialized) return;
        UpdateArrows();
        MonthChanged?.Invoke(this, EventArgs.Empty);
    }

    // The arrows are greyed out at the very first and last month of the year list.
    private void UpdateArrows()
    {
        if (SelectedMonth is not DateOnly current)
        {
            PrevButton.IsEnabled = NextButton.IsEnabled = false;
            return;
        }
        PrevButton.IsEnabled = current > new DateOnly(_minYear, 1, 1);
        NextButton.IsEnabled = current < new DateOnly(_maxYear, 12, 1);
    }
}
