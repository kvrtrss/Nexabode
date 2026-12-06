using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Nexabode.Data;
using Nexabode.Services;

namespace Nexabode.Views;

// Two read-only views of what already happened, built from the existing records (nothing is stored for them):
//  - one tenant: every stay, charge, payment, receipt and change, newest first, grouped by month
//  - one charge: its whole life from the stay to settled, oldest first, joined by a line
public partial class TenantTimelineWindow : Window
{
    private const string AllKinds = "Everything";
    private const string MoneyKind = "Charges and payments";
    private const string StayKind = "Stay and changes";

    private readonly List<TimelineItem> _items;
    private readonly bool _flow;

    private TenantTimelineWindow(string title, string sub, List<TimelineItem> items, bool flow)
    {
        InitializeComponent();
        Title = title;
        TitleText.Text = title;
        SubText.Text = sub;
        _items = items;
        _flow = flow;

        if (!flow)
        {
            FilterPanel.Visibility = Visibility.Visible;
            FilterBox.ItemsSource = new[] { AllKinds, MoneyKind, StayKind };
            FilterBox.SelectedIndex = 0;   // draws the list
        }
        else
        {
            Draw();
        }
    }

    // ---------- Opening it ----------

    public static void ShowForTenant(Window? owner, int tenantId, string tenantName)
    {
        List<TimelineItem> items;
        using (var db = AppDb.Create())
            items = TenantTimeline.ForTenant(db, tenantId, DateOnly.FromDateTime(Clock.Today));

        Open(owner, new TenantTimelineWindow($"Timeline: {tenantName}",
            "Everything that happened to this tenant, newest first, with the amounts that were entered.", items, false));
    }

    public static void ShowForCharge(Window? owner, int chargeId)
    {
        ChargeFlow? flow;
        using (var db = AppDb.Create())
            flow = TenantTimeline.ForCharge(db, chargeId, DateOnly.FromDateTime(Clock.Today));

        if (flow == null)
        {
            Say.Info("That charge could not be found.", owner);
            return;
        }

        Open(owner, new TenantTimelineWindow($"{flow.Title}: {flow.Tenant}",
            $"From the stay to how it ended. Amount {flow.Amount}.", flow.Steps, true));
    }

    private static void Open(Window? owner, TenantTimelineWindow window)
    {
        if (owner != null) window.Owner = owner;
        window.ShowDialog();
    }

    // ---------- Drawing ----------

    private Brush Res(string key) => (Brush)FindResource(key);

    // The color of a kind of card: Stay indigo, Billing amber, Payment green (the same as Change history).
    private Brush Cat(string category, string part) =>
        (Brush)(TryFindResource($"Cat{category}{part}Brush") ?? FindResource($"CatOther{part}Brush"));

    private void Filter_Changed(object sender, SelectionChangedEventArgs e) => Draw();

    private void Draw()
    {
        ListPanel.Children.Clear();

        var items = _items.AsEnumerable();
        if (!_flow)
        {
            var kind = FilterBox.SelectedItem as string ?? AllKinds;
            if (kind == MoneyKind) items = items.Where(i => i.Category is "Billing" or "Payment");
            else if (kind == StayKind) items = items.Where(i => i.Category is not ("Billing" or "Payment"));
        }
        var shown = items.ToList();

        if (!_flow) CountText.Text = _items.Count == 0 ? "" : $"{shown.Count} of {_items.Count}";

        if (shown.Count == 0)
        {
            ListPanel.Children.Add(new TextBlock
            {
                Text = _items.Count == 0 ? "Nothing has happened yet." : "Nothing matches.",
                Style = (Style)FindResource("MutedText"),
                Margin = new Thickness(0, 12, 0, 0)
            });
            return;
        }

        if (_flow)
        {
            for (var i = 0; i < shown.Count; i++)
                ListPanel.Children.Add(MakeStep(shown[i], isFirst: i == 0, isLast: i == shown.Count - 1));
            return;
        }

        string? month = null;
        foreach (var item in shown)
        {
            var heading = item.Date.ToString("MMMM yyyy");
            if (heading != month)
            {
                ListPanel.Children.Add(new TextBlock
                {
                    Text = heading,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Res("AppSecondaryBrush"),
                    Margin = new Thickness(0, month == null ? 0 : 14, 0, 6)
                });
                month = heading;
            }
            ListPanel.Children.Add(MakeCard(item, Fmt.Date(item.Date)));
        }
    }

    // One card: the sentence, its status and amount, then the lines under it. Muted items (voided, cancelled,
    // not yet happened) are drawn softer, and their words stay, so color is never the only clue.
    private Border MakeCard(TimelineItem item, string whenText)
    {
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var title = new StackPanel { Orientation = Orientation.Horizontal };
        title.Children.Add(new TextBlock
        {
            Text = item.Title,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = Res("AppTextBrush"),
            TextDecorations = item.Status is "Voided" or "Cancelled" ? TextDecorations.Strikethrough : null
        });
        if (item.Status != "")
            title.Children.Add(new ContentPresenter
            {
                Content = item.Status,
                ContentTemplate = (DataTemplate)FindResource("StatusBadgeTemplate"),
                Margin = new Thickness(10, 0, 0, 0)
            });
        head.Children.Add(title);

        var right = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
        if (item.Amount != "")
            right.Children.Add(new TextBlock
            {
                Text = item.Amount,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Right,
                Foreground = Res("AppTextBrush")
            });
        right.Children.Add(new TextBlock
        {
            Text = whenText,
            FontSize = 13,
            HorizontalAlignment = HorizontalAlignment.Right,
            Foreground = Res("AppSecondaryBrush")
        });
        Grid.SetColumn(right, 1);
        head.Children.Add(right);

        var body = new StackPanel();
        body.Children.Add(head);

        if (item.Subtitle != "")
            body.Children.Add(new TextBlock
            {
                Text = item.Subtitle,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Res("AppSecondaryBrush"),
                Margin = new Thickness(0, 2, 0, 0)
            });

        foreach (var line in item.Lines)
            body.Children.Add(new TextBlock
            {
                Text = "•  " + line,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Res("AppSecondaryBrush"),
                Margin = new Thickness(0, 3, 0, 0)
            });

        // A colored edge on the left, in the color of the kind of card.
        var edge = new Border { Width = 4, Background = Cat(item.Category, "Bar"), CornerRadius = new CornerRadius(5, 0, 0, 5) };
        var content = new Border { Padding = new Thickness(14, 10, 14, 10), Child = body };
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
            Opacity = item.Muted ? 0.7 : 1,
            Child = row
        };
    }

    // One step of a charge's life: a dot on a vertical line, then the card.
    private Grid MakeStep(TimelineItem item, bool isFirst, bool isLast)
    {
        var rail = new Grid { Width = 26 };
        rail.RowDefinitions.Add(new RowDefinition { Height = new GridLength(14) });
        rail.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // The line runs behind the dot: from the dot down to the next step. The first step has nothing above it,
        // the last has nothing below it.
        if (!(isFirst && isLast))
        {
            var line = new Border
            {
                Width = 2,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = isLast ? VerticalAlignment.Top : VerticalAlignment.Stretch,
                Height = isLast ? 14 : double.NaN,
                Background = Res("AppBorderBrush"),
                Margin = new Thickness(0, isFirst ? 14 : 0, 0, 0)
            };
            Grid.SetRowSpan(line, 2);
            rail.Children.Add(line);
        }

        var dot = new System.Windows.Shapes.Ellipse
        {
            Width = 12,
            Height = 12,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 8, 0, 0),
            Fill = Cat(item.Category, "Bar")
        };
        rail.Children.Add(dot);

        var card = MakeCard(item, item.WhenText);
        card.Margin = new Thickness(0, 0, 0, 10);
        Grid.SetColumn(card, 1);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(rail);
        grid.Children.Add(card);
        return grid;
    }
}
