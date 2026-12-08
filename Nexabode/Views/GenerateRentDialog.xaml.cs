using System.Windows;
using System.Windows.Controls;
using Nexabode.Services;

namespace Nexabode.Views;

// What the person chose in the Generate rent window.
public sealed record GenerateRentChoice(List<RentBillingPage.RentRow> Rows, DateOnly UsualDue, bool FullRent);

// The window for generating rent. It works like Record a payment: choose who the rent is for (one tenant's stay, or
// everyone whose rent is still to be generated), then choose how it is charged (the whole month, or partial by the days
// stayed) and the due date. Clicking the button is the confirmation, so there is no separate "Are you sure?" step.
public partial class GenerateRentDialog : Window
{
    // One entry in the "Generate rent for" list: a single stay, or everyone not yet generated.
    public sealed class WhoOption
    {
        public string Display { get; init; } = "";
        public int? OccupancyId { get; init; }   // null = everyone
        public bool Everyone => OccupancyId == null;
    }

    public sealed class PreviewLine
    {
        public string Tenant { get; init; } = "";
        public string Details { get; init; } = "";
        public string Rent { get; init; } = "";
    }

    private readonly Func<bool, DateOnly, List<RentBillingPage.RentRow>> _build;
    private Dictionary<int, RentBillingPage.RentRow> _whole = new();     // rent if every tenant is charged the full month
    private Dictionary<int, RentBillingPage.RentRow> _partial = new();   // rent if partial months are charged by days
    private DateOnly _usualDue;
    private bool _wantPartial;    // what the person asked for; a tenant with several stays may be forced to days anyway
    private bool _ready;
    private bool _updating;
    private GenerateRentChoice? _choice;

    private GenerateRentDialog(string monthName, DateOnly usualDue, bool fullRent,
                               Func<bool, DateOnly, List<RentBillingPage.RentRow>> build, int? occupancyId)
    {
        InitializeComponent();
        _build = build;
        _usualDue = usualDue;
        _wantPartial = !fullRent;   // the setting says "full rent", the choice here says "partial"

        TitleText.Text = $"Generate rent for {monthName}";
        DuePicker.SelectedDate = usualDue.ToDateTime(TimeOnly.MinValue);
        (_wantPartial ? PartialRadio : WholeRadio).IsChecked = true;

        Recalculate();
        LoadWho(occupancyId);

        _ready = true;
        UpdateAll();
        Loaded += (_, _) => WhoCombo.Focus();
    }

    // 'build' works out the rent that is still to be generated for a given partial-month option and due date.
    // 'occupancyId' fills in the tenant when the window is opened from an ungenerated row on the page.
    // Returns null when the window is cancelled.
    public static GenerateRentChoice? Ask(Window? owner, string monthName, DateOnly usualDue, bool fullRent,
                                          Func<bool, DateOnly, List<RentBillingPage.RentRow>> build,
                                          int? occupancyId = null)
    {
        var dialog = new GenerateRentDialog(monthName, usualDue, fullRent, build, occupancyId);
        if (owner != null) dialog.Owner = owner;
        return dialog.ShowDialog() == true ? dialog._choice : null;
    }

    // ---------- Who ----------

    // Both ways of charging are worked out, so each choice can show its own amount before it is picked.
    private void Recalculate()
    {
        _whole = _build(true, _usualDue).ToDictionary(r => r.OccupancyId);
        _partial = _build(false, _usualDue).ToDictionary(r => r.OccupancyId);
    }

    private void LoadWho(int? occupancyId)
    {
        var rows = _whole.Values.OrderBy(r => r.Tenant).ThenBy(r => r.Bed).ToList();
        var options = new List<WhoOption>();

        if (rows.Count > 1)
            options.Add(new WhoOption { Display = $"Everyone not yet generated ({rows.Count})" });

        foreach (var row in rows)
        {
            // Two stays with the same tenant and bed (rare) are told apart by their details.
            var clash = rows.Count(r => r.Tenant == row.Tenant && r.Bed == row.Bed) > 1;
            options.Add(new WhoOption
            {
                OccupancyId = row.OccupancyId,
                Display = clash ? $"{row.Tenant}  -  {row.Bed}  ({row.Details})" : $"{row.Tenant}  -  {row.Bed}"
            });
        }

        _updating = true;
        WhoCombo.ItemsSource = options;
        // Opened from a row: that tenant. Only one left to do: that one. Otherwise the person chooses.
        WhoCombo.SelectedItem = occupancyId != null
            ? options.FirstOrDefault(o => o.OccupancyId == occupancyId)
            : rows.Count == 1 ? options.FirstOrDefault() : null;
        _updating = false;
    }

    private WhoOption? Who => WhoCombo.SelectedItem as WhoOption;

    // The stays the rent will be created for.
    private List<int> ChosenIds() => Who switch
    {
        null => new List<int>(),
        { Everyone: true } => _whole.Keys.ToList(),
        var one => _whole.ContainsKey(one.OccupancyId!.Value) ? new List<int> { one.OccupancyId!.Value } : new List<int>()
    };

    // A tenant with more than one stay in the month is always billed by days, so the full rent is not charged twice.
    private bool ForcedByDays(int id) => _whole.TryGetValue(id, out var row) && row.ByDaysBecauseOfSeveralStays;

    private bool IsPartialStay(int id) =>
        _partial.TryGetValue(id, out var row) && row.Details.StartsWith("Rent (", StringComparison.Ordinal);

    // ---------- Showing what the choice means ----------

    private void Who_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_ready && !_updating) UpdateAll();
    }

    private void Due_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _updating) return;
        if (DuePicker.SelectedDate is DateTime picked) _usualDue = DateOnly.FromDateTime(picked);
        Recalculate();
        UpdateAll();
    }

    private void Options_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready || _updating) return;
        _wantPartial = PartialRadio.IsChecked == true;
        UpdateAll();
    }

    // The rows for what is chosen, in the way of charging that applies to each (a forced-by-days tenant is always by days).
    private List<RentBillingPage.RentRow> ChosenRows(bool partial) =>
        ChosenIds()
            .Select(id => partial || ForcedByDays(id) ? _partial[id] : _whole[id])
            .OrderBy(r => r.Tenant).ThenBy(r => r.Bed)
            .ToList();

    private void UpdateAll()
    {
        var ids = ChosenIds();
        var single = Who is { Everyone: false } && ids.Count == 1 ? ids[0] : (int?)null;

        _updating = true;

        // The two ways of charging, each with what it comes to for this choice.
        var wholeTotal = ids.Sum(id => ForcedByDays(id) ? _partial[id].Amount : _whole[id].Amount);
        var partialTotal = ids.Sum(id => _partial[id].Amount);
        var forcedSingle = single is int s && ForcedByDays(s);

        WholeRadio.Content = ids.Count == 0 ? "Whole month (the full monthly rent)"
                           : $"Whole month  -  {Fmt.Peso(wholeTotal)}";
        PartialRadio.Content = ids.Count == 0 ? "Partial month (by the days stayed)"
                             : $"Partial month, by the days stayed  -  {Fmt.Peso(partialTotal)}";

        WholeRadio.IsEnabled = ids.Count > 0 && !forcedSingle;
        PartialRadio.IsEnabled = ids.Count > 0;

        var partialNow = _wantPartial || forcedSingle;
        WholeRadio.IsChecked = !partialNow;
        PartialRadio.IsChecked = partialNow;

        _updating = false;

        // What the choice means for this person (or these people).
        if (ids.Count == 0)
        {
            ModeHint.Text = "";
        }
        else if (forcedSingle)
        {
            ModeHint.Text = "This tenant has more than one stay this month (for example after a bed change), so each stay is billed by days. " +
                            "That way the full rent is not charged twice. If one of the stays was entered by mistake, cancel it " +
                            "under Stay history on the Tenants page and the choice comes back.";
        }
        else if (!ids.Any(IsPartialStay))
        {
            ModeHint.Text = ids.Count == 1
                ? "This stay covers the whole month, so both choices come to the same amount."
                : "Everyone here stayed the whole month, so both choices come to the same amount.";
        }
        else
        {
            ModeHint.Text = "Whole month charges the full monthly rent even for a month stayed only in part. " +
                            "Partial month charges a stay that does not cover the whole month by its days.";
        }

        // Who, and a look at what will be created.
        WhoHint.Text = Who is null ? "Select who to generate rent for."
                     : Who.Everyone ? $"Creates the rent that is still to be generated for {Fmt.Count(ids.Count, "stay")}."
                     : ids.Count == 1 ? $"One charge, for {_whole[ids[0]].Bed}."
                     : "That rent has already been generated.";

        var rows = ChosenRows(partialNow);
        PreviewGrid.ItemsSource = rows.Select(r => new PreviewLine
        {
            Tenant = r.Tenant,
            Details = r.Details,
            Rent = Fmt.Peso(r.Amount)
        }).ToList();
        var showList = Who is { Everyone: true };
        ListLabel.Visibility = PreviewGrid.Visibility = showList ? Visibility.Visible : Visibility.Collapsed;

        GenerateButton.IsEnabled = rows.Count > 0;
        GenerateButton.Content = rows.Count switch
        {
            0 => "Generate rent",
            1 => "Generate 1 charge",
            _ => $"Generate {rows.Count} charges"
        };

        SummaryText.Text = rows.Count == 0
            ? ""
            : $"{Fmt.Count(rows.Count, "charge")}, totalling {Fmt.Peso(rows.Sum(r => r.Amount))}.";
        NoteText.Text = rows.Count == 0
            ? ""
            : "A charge can be voided later in Billing Charges if it was created by mistake." +
              (Who is { Everyone: true } ? ByDaysNote(ids) : "");
    }

    // Said out loud, because otherwise the choice seems to do nothing for these tenants: a tenant with more than one stay
    // in the month (for example after a bed change) is always billed by days, so the full rent is not charged twice.
    private string ByDaysNote(List<int> ids)
    {
        var names = ids.Where(ForcedByDays).Select(id => _whole[id].Tenant).Distinct().ToList();
        if (names.Count == 0) return "";

        return $"\n\n{string.Join(", ", names)} {(names.Count == 1 ? "has" : "have")} more than one stay this month, " +
               $"so {(names.Count == 1 ? "is" : "are")} billed by days whatever you choose above. " +
               "That way the full rent is not charged twice.";
    }

    // ---------- Generating ----------

    private void Generate_Click(object sender, RoutedEventArgs e)
    {
        var ids = ChosenIds();
        var partialNow = _wantPartial || (Who is { Everyone: false } && ids.Count == 1 && ForcedByDays(ids[0]));
        var rows = ChosenRows(partialNow);
        if (rows.Count == 0) return;

        // The remembered choice is the person's own, not one forced by a second stay.
        _choice = new GenerateRentChoice(rows, _usualDue, FullRent: !_wantPartial);
        DialogResult = true;
    }
}
