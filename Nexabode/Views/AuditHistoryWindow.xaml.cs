using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Nexabode.Data;
using Nexabode.Models;
using Nexabode.Services;

namespace Nexabode.Views;

// The change history. By default it reads like a timeline: one card for each action, in plain words, grouped
// by day. "Technical view" shows every stored record in a table instead, exactly as it was saved.
// Person and dates narrow what is loaded from the database; the kind of change and the search words narrow what is
// already loaded. Export saves what is listed, with all the filters applied.
public partial class AuditHistoryWindow : Window
{
    private const string EveryoneText = "Everyone";

    // One stored record, for the technical table.
    public class Row
    {
        public string When { get; set; } = "";
        public string Administrator { get; set; } = "";
        public string Tenant { get; set; } = "";
        public string Record { get; set; } = "";
        public string Category { get; set; } = "";
        public string Field { get; set; } = "";
        public string OldValue { get; set; } = "";
        public string NewValue { get; set; } = "";
        public string Reason { get; set; } = "";
        public string Exception { get; set; } = "";
        public AuditItem Item { get; set; } = null!;   // the stored record itself, for the export
    }

    private readonly List<Row> _rows = new();
    private readonly List<HistoryEvent> _events = new();
    private Dictionary<int, string> _tenantNames = new();
    private readonly int? _tenantId;
    private readonly bool _forOneTenant;
    private bool _ready;
    private bool _hasMore;
    private List<Row> _shownRows = new();           // what the technical table lists now
    private List<HistoryEvent> _shownEvents = new(); // what the timeline lists now

    private AuditHistoryWindow(int? tenantId, string? tenantName)
    {
        InitializeComponent();
        DatePickerLock.SetAllowClear(FromPicker, true);   // an empty From or To day means no limit, so each can be cleared on its own
        DatePickerLock.SetAllowClear(ToPicker, true);
        Title = tenantName == null ? "Change history" : $"Change history: {tenantName}";
        TitleText.Text = Title;
        _tenantId = tenantId;
        _forOneTenant = tenantId != null;

        CategoryBox.ItemsSource = AuditWording.Categories;
        CategoryBox.SelectedIndex = 0;

        using (var db = AppDb.Create())
        {
            var people = new List<string> { EveryoneText };
            people.AddRange(AuditLogQuery.People(db, tenantId));
            PersonBox.ItemsSource = people;
            PersonBox.SelectedIndex = 0;
        }

        Reload();
    }

    // Shows the history of one tenant, or of everyone when no tenant is given.
    public static void ShowFor(Window? owner, int? tenantId = null, string? tenantName = null)
    {
        var window = new AuditHistoryWindow(tenantId, tenantName);
        if (owner != null) window.Owner = owner;
        window.ShowDialog();
    }

    // ---------- Loading: person and dates are asked of the database ----------

    private string? SelectedPerson =>
        PersonBox.SelectedItem is string p && p != EveryoneText ? p : null;

    private DateOnly? FromDay => FromPicker.SelectedDate is DateTime d ? DateOnly.FromDateTime(d) : null;
    private DateOnly? ToDay => ToPicker.SelectedDate is DateTime d ? DateOnly.FromDateTime(d) : null;

    // The From day is after the To day: nothing can match, so nothing is loaded and the person is told why.
    private bool DatesBackwards => FromDay != null && ToDay != null && FromDay > ToDay;

    private void Reload()
    {
        _ready = false;
        _rows.Clear();
        _events.Clear();
        _hasMore = false;

        if (!DatesBackwards)
        {
            using var db = AppDb.Create();
            var page = AuditLogQuery.Load(db, _tenantId, SelectedPerson, FromDay, ToDay);
            _tenantNames = db.Tenants.ToDictionary(t => t.Id, t => t.FullName);
            _hasMore = page.HasMore;

            foreach (var a in page.Entries)
            {
                _rows.Add(new Row
                {
                    When = AuditExport.When(a.ChangedAt),
                    Administrator = a.Administrator,
                    Tenant = TenantName(a.TenantId),
                    Record = a.EntityType,
                    Category = AuditWording.CategoryOf(a.EntityType),
                    Field = a.Field,
                    OldValue = a.OldValue ?? "-",
                    NewValue = a.NewValue ?? "-",
                    Reason = a.Reason,
                    Exception = a.IsConflictException ? "Yes" : "",
                    Item = ToItem(a)
                });
            }

            _events.AddRange(AuditWording.Group(page.Entries.Select(ToItem)));
        }

        _ready = true;
        ApplyFilter();
    }

    private static AuditItem ToItem(AuditLogEntry a) =>
        new(a.Id, a.ChangedAt, a.Administrator, a.EntityType, a.Field, a.OldValue, a.NewValue,
            a.Reason, a.IsConflictException, a.TenantId, a.EntityId);

    private string TenantName(int? id) => id is int i && _tenantNames.TryGetValue(i, out var n) ? n : "";

    private string SelectedCategory => CategoryBox.SelectedItem as string ?? AuditWording.AllCategories;

    private Brush Res(string key) => (Brush)FindResource(key);

    // The color of a kind of change: part is "Fill", "Text" or "Bar". An unknown kind gets the neutral one.
    private Brush Cat(string category, string part) =>
        (Brush)(TryFindResource($"Cat{category}{part}Brush") ?? FindResource($"CatOther{part}Brush"));

    // ---------- Filtering ----------

    private void ApplyFilter()
    {
        if (!_ready) return;

        var backwards = DatesBackwards;

        var query = SearchBox.Text.Trim();
        var category = SelectedCategory;
        var technical = TechCheck.IsChecked == true;

        CardScroll.Visibility = technical ? Visibility.Collapsed : Visibility.Visible;
        HistoryGrid.Visibility = technical ? Visibility.Visible : Visibility.Collapsed;
        ExportButton.IsEnabled = !backwards;

        var more = _hasMore
            ? $" Only the newest {AuditLogQuery.Limit:N0} are loaded. Choose a From date to see older ones."
            : "";
        var narrowed = SelectedPerson != null || FromDay != null || ToDay != null;

        if (backwards)
        {
            _shownRows = new List<Row>();
            _shownEvents = new List<HistoryEvent>();
            HistoryGrid.ItemsSource = _shownRows;
            DrawCards(_shownEvents);
            CountText.Text = "The From date is after the To date. Change one of them to see changes.";
            return;
        }

        if (technical)
        {
            _shownRows = _rows
                .Where(r => category == AuditWording.AllCategories || r.Category == category)
                .Where(r => query == "" || string.Join(" ", r.When, r.Administrator, r.Tenant, r.Record, r.Field,
                                                       r.OldValue, r.NewValue, r.Reason)
                                .Contains(query, StringComparison.OrdinalIgnoreCase))
                .ToList();
            HistoryGrid.ItemsSource = _shownRows;
            CountText.Text = _rows.Count == 0
                ? (narrowed ? "No records match the person and dates chosen." : "No changes recorded yet.")
                : $"{_shownRows.Count} of {_rows.Count} records (newest first).{more}";
            return;
        }

        _shownEvents = _events
            .Where(e => category == AuditWording.AllCategories || e.Category == category)
            .Where(e => AuditWording.Matches(e, TenantName(e.TenantId), query))
            .ToList();

        DrawCards(_shownEvents);
        CountText.Text = _events.Count == 0
            ? (narrowed ? "No changes match the person and dates chosen." : "No changes recorded yet.")
            : $"{_shownEvents.Count} of {_events.Count} changes (newest first).{more}";
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();
    private void Filter_Changed(object sender, SelectionChangedEventArgs e) => ApplyFilter();
    private void Technical_Changed(object sender, RoutedEventArgs e) => ApplyFilter();
    private void Person_Changed(object sender, SelectionChangedEventArgs e) { if (_ready) Reload(); }
    private void Date_Changed(object sender, SelectionChangedEventArgs e) { if (_ready) Reload(); }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        _ready = false;   // set every filter back first, then load once
        SearchBox.Text = "";
        CategoryBox.SelectedIndex = 0;
        PersonBox.SelectedIndex = 0;
        FromPicker.SelectedDate = null;
        ToPicker.SelectedDate = null;
        Reload();
    }

    // ---------- Export ----------

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var technical = TechCheck.IsChecked == true;
        var count = technical ? _shownRows.Count : _shownEvents.Count;
        if (count == 0)
        {
            Say.Info("There is nothing to export. Change the filters so that some changes are listed.", this);
            return;
        }

        var kind = SelectedCategory == AuditWording.AllCategories ? null : SelectedCategory;
        var save = new SaveFileDialog
        {
            Title = "Export the change history",
            Filter = "Excel file (*.csv)|*.csv",
            DefaultExt = ".csv",
            AddExtension = true,
            FileName = AuditExport.FileName(Clock.Today, kind),
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        };
        if (save.ShowDialog(this) != true) return;

        var csv = technical
            ? AuditExport.RecordsCsv(_shownRows.Select(r => r.Item), TenantName)
            : AuditExport.EventsCsv(_shownEvents, TenantName);

        try
        {
            // With the byte order mark, so Excel reads the peso sign and names with accents correctly.
            File.WriteAllText(save.FileName, csv, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Say.Error("The file could not be saved. If it is open in Excel, close it and try again.\n\nDetails: " + ex.Message, this);
            return;
        }

        var name = Path.GetFileName(save.FileName);
        AuditService.RecordQuietly("Security", "History exported", null, name,
                                   $"{Fmt.Count(count, technical ? "record" : "change")} saved to {name}");

        Say.Info($"{Fmt.Count(count, technical ? "record" : "change")} saved to:\n{save.FileName}", this);
    }

    // ---------- The timeline ----------

    private void DrawCards(List<HistoryEvent> events)
    {
        CardPanel.Children.Clear();

        if (events.Count == 0)
        {
            CardPanel.Children.Add(new TextBlock
            {
                Text = _events.Count == 0 ? "Nothing has been recorded yet." : "No changes match.",
                Style = (Style)FindResource("MutedText"),
                Margin = new Thickness(0, 12, 0, 0)
            });
            return;
        }

        var today = DateTime.Now;
        string? currentDay = null;

        foreach (var e in events)
        {
            var day = AuditWording.DayLabel(e.When, today);
            if (day != currentDay)
            {
                CardPanel.Children.Add(new TextBlock
                {
                    Text = day,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Res("AppSecondaryBrush"),
                    Margin = new Thickness(0, currentDay == null ? 0 : 14, 0, 6)
                });
                currentDay = day;
            }

            CardPanel.Children.Add(MakeCard(e));
        }
    }

    private Border MakeCard(HistoryEvent e)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // The kind of change, as a soft colored label: Stay indigo, Billing amber, Payment green, Account teal,
        // Security rose. The word stays on it, so the color is never the only clue.
        var badge = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(9, 2, 9, 2),
            Margin = new Thickness(0, 1, 14, 0),
            VerticalAlignment = VerticalAlignment.Top,
            MinWidth = 66,
            Background = Cat(e.Category, "Fill"),
            Child = new TextBlock
            {
                Text = e.Category,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = Cat(e.Category, "Text")
            }
        };
        grid.Children.Add(badge);

        // The sentence, what else changed with it, and why.
        var text = new StackPanel();
        text.Children.Add(new TextBlock
        {
            Text = e.Title,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Res("AppTextBrush")
        });

        foreach (var detail in e.Details)
            text.Children.Add(new TextBlock
            {
                Text = "\u2022  " + detail,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Res("AppSecondaryBrush"),
                Margin = new Thickness(0, 3, 0, 0)
            });

        text.Children.Add(new TextBlock
        {
            Text = e.ReasonLabel + ": " + e.Reason,
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Res("AppSecondaryBrush"),
            Margin = new Thickness(0, 5, 0, 0)
        });

        if (e.IsException)
            text.Children.Add(new TextBlock
            {
                Text = "Saved although it overlaps another stay (accepted by the person who made the change).",
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Res("DangerBrush"),
                Margin = new Thickness(0, 5, 0, 0)
            });

        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        // When, by whom, and for which tenant.
        var meta = new StackPanel { Margin = new Thickness(16, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
        meta.Children.Add(new TextBlock
        {
            Text = AuditWording.TimeText(e.When),
            HorizontalAlignment = HorizontalAlignment.Right,
            Foreground = Res("AppTextBrush")
        });
        meta.Children.Add(new TextBlock
        {
            Text = "by " + e.Administrator,
            FontSize = 13,
            HorizontalAlignment = HorizontalAlignment.Right,
            Foreground = Res("AppSecondaryBrush")
        });
        var tenant = TenantName(e.TenantId);
        if (!_forOneTenant && tenant != "")
            meta.Children.Add(new TextBlock
            {
                Text = tenant,
                FontSize = 13,
                HorizontalAlignment = HorizontalAlignment.Right,
                Foreground = Res("AppSecondaryBrush")
            });
        Grid.SetColumn(meta, 2);
        grid.Children.Add(meta);

        // A colored edge on the left, in the color of the kind of change, so the list can be scanned by color.
        var edge = new Border { Width = 4, Background = Cat(e.Category, "Bar"), CornerRadius = new CornerRadius(5, 0, 0, 5) };
        var content = new Border { Padding = new Thickness(14, 11, 14, 11), Child = grid };
        Grid.SetColumn(content, 1);

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(edge);
        row.Children.Add(content);

        return new Border
        {
            Margin = new Thickness(0, 0, 0, 8),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            BorderBrush = Res("AppBorderBrush"),
            Background = Res("AppSurfaceBrush"),
            Child = row
        };
    }
}
