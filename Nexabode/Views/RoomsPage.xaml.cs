using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.EntityFrameworkCore;
using Nexabode.Data;
using Nexabode.Models;
using Nexabode.Services;

namespace Nexabode.Views;

public partial class RoomsPage : Page
{
    public class OccupantInfo
    {
        public string Name { get; set; } = "";
        public string? Gender { get; set; }
        public string BedLabel { get; set; } = "";
        public DateOnly MoveIn { get; set; }
        public bool IsReserved { get; set; }
        public DateOnly? MoveOut { get; set; }
        public string OverlapNote { get; set; } = "";
        public int StayId { get; set; }
    }

    public class BedInfo
    {
        public int Id { get; set; }
        public string Label { get; set; } = "";
        public decimal Rate { get; set; }
        public bool IsActive { get; set; }
        public bool IsMaintenance { get; set; }   // this bed's own maintenance flag (the status also says Maintenance when its room is)
        public bool IsArchived { get; set; }      // hidden from the list
        public bool HasOverlap => Occupants.Any(o => o.OverlapNote != "");
        public string Status { get; set; } = "";
        public List<OccupantInfo> Occupants { get; set; } = new();
    }

    public class RoomInfo
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public string? Floor { get; set; }
        public string? Notes { get; set; }
        public bool IsActive { get; set; }
        public bool IsMaintenance { get; set; }
        public bool IsArchived { get; set; }
        public string Status => RoomStatusRules.RoomStatus(IsActive, IsMaintenance);
        public List<BedInfo> Beds { get; set; } = new();
    }

    private List<RoomInfo> _rooms = new();
    private int? _roomId;
    private int? _bedId;
    private string _filter = "All";       // the bed status being shown: "All", or one of the bed statuses
    private string _roomFilter = "All";   // the room status being shown: "All", "Active", "Maintenance" or "Inactive"

    public RoomsPage()
    {
        InitializeComponent();
        Loaded += (_, _) => Reload();
    }

    // ---------- Helpers ----------


    // Windows opened from the details window belong to it, so they appear above it.
    private Window? Owner => (Window?)_details ?? Window.GetWindow(this);

    private static Brush Res(string key) => (Brush)Application.Current.FindResource(key);

    private static string? Blank(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static bool TryMoney(string text, out decimal value) =>
        decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out value) && value >= 0;

    private static string ToneOf(string status) => status switch
    {
        "Available" => "Success",
        "Occupied" => "Occupied",
        "Reserved" => "Warning",
        "Maintenance" => "Info",
        _ => "Neutral"
    };

    private static string StatusOf(Room room, Bed bed, DateOnly? moveIn, DateOnly today) =>
        RoomStatusRules.BedStatus(room.IsActive, room.IsMaintenance, bed.IsActive, bed.IsMaintenance, moveIn, today);

    // Hidden rooms and beds are left out of the list, the counts and the legend until "Show hidden" is ticked.
    private bool ShowHidden => ShowHiddenCheck.IsChecked == true;
    private IEnumerable<RoomInfo> VisibleRooms() => _rooms.Where(r => ShowHidden || !r.IsArchived);
    private List<BedInfo> VisibleBeds(RoomInfo r) => r.Beds.Where(b => ShowHidden || !b.IsArchived).ToList();

    private void ShowHidden_Changed(object sender, RoutedEventArgs e)
    {
        if (RoomWrap == null) return;
        Render();
    }

    private RoomInfo? CurrentRoom => _rooms.FirstOrDefault(r => r.Id == _roomId);
    private BedInfo? SelectedBed => CurrentRoom?.Beds.FirstOrDefault(b => b.Id == _bedId);

    internal void Reload(int? selectRoom = null)
    {
        if (selectRoom != null && selectRoom != _roomId)
        {
            _roomId = selectRoom;
            _bedId = null;
        }

        var today = DateOnly.FromDateTime(DateTime.Today);

        using var db = AppDb.Create();

        var openStays = db.Occupancies
            .Include(o => o.Tenant)
            .CurrentOrUpcoming(today)
            .ToList();

        var moveIns = openStays
            .GroupBy(o => o.BedId)
            .ToDictionary(g => g.Key, g => g.Min(o => o.MoveInDate));

        var staysByBed = openStays
            .GroupBy(o => o.BedId)
            .ToDictionary(g => g.Key, g => g.OrderBy(o => o.MoveInDate).ToList());

        _rooms = db.Rooms
            .Include(r => r.Beds)
            .OrderBy(r => r.RoomName)
            .ToList()
            .Select(r => new RoomInfo
            {
                Id = r.Id,
                Name = r.RoomName,
                Floor = FloorRules.Normalize(r.Floor),   // older rooms may have it typed differently or not at all
                Notes = r.Notes,
                IsActive = r.IsActive,
                IsMaintenance = r.IsMaintenance,
                IsArchived = r.IsArchived,
                Beds = r.Beds
                    .OrderBy(b => b.BedLabel)
                    .Select(b => new BedInfo
                    {
                        Id = b.Id,
                        Label = b.BedLabel,
                        Rate = b.MonthlyRate,
                        IsActive = b.IsActive,
                        IsMaintenance = b.IsMaintenance,
                        IsArchived = b.IsArchived,
                        Status = StatusOf(r, b, MoveInOf(moveIns, b.Id), today),
                        Occupants = OccupantsOf(staysByBed, b, today)
                    })
                    .ToList()
            })
            .ToList();

        if (_roomId != null && CurrentRoom == null) _roomId = null;

        Render();
    }

    private static DateOnly? MoveInOf(Dictionary<int, DateOnly> map, int bedId) =>
        map.TryGetValue(bedId, out var date) ? date : null;

    private static string SpanText(DateSpan s) =>
        s.End is DateOnly e
            ? (e == s.Start ? Fmt.Date(s.Start) : $"{Fmt.Date(s.Start)} to {Fmt.Date(e)}")
            : $"{Fmt.Date(s.Start)} onward";

    private static List<OccupantInfo> OccupantsOf(Dictionary<int, List<Occupancy>> map, Bed bed, DateOnly today)
    {
        if (!map.TryGetValue(bed.Id, out var stays)) return new List<OccupantInfo>();

        return stays.Select(o =>
        {
            var range = new StayRange(o.Id, o.MoveInDate, o.MoveOutDate);

            // Other stays on this bed that share days with this one.
            var clashes = stays
                .Where(other => other.Id != o.Id)
                .Select(other => (Other: other,
                                  Span: StayRules.Overlap(range, new StayRange(other.Id, other.MoveInDate, other.MoveOutDate))))
                .Where(x => x.Span != null)
                .Select(x => $"{x.Other.Tenant.FullName} ({SpanText(x.Span!.Value)})")
                .ToList();

            return new OccupantInfo
            {
                StayId = o.Id,
                Name = o.Tenant.FullName,
                Gender = GenderRules.Normalize(o.Tenant.Gender),
                BedLabel = bed.BedLabel,
                MoveIn = o.MoveInDate,
                MoveOut = o.MoveOutDate,
                IsReserved = o.MoveInDate > today,
                OverlapNote = clashes.Count == 0 ? "" : "Overlaps with " + string.Join(", ", clashes)
            };
        }).ToList();
    }

    private void Render()
    {
        RenderChips();
        RenderRooms();
        _details?.Refresh();   // keeps an open details window up to date after every action
    }

    // ---------- Room details: their own window ----------

    private RoomDetailsWindow? _details;

    internal RoomInfo? RoomFor(int id) => _rooms.FirstOrDefault(r => r.Id == id);

    // The bed chosen in the details window. The bed actions below work on it.
    internal int? BedId
    {
        get => _bedId;
        set => _bedId = value;
    }

    private void OpenDetails(int roomId)
    {
        if (_details != null) return;

        _roomId = roomId;
        _bedId = null;
        Render();   // highlights the room's card

        var window = new RoomDetailsWindow(this, roomId);
        if (Owner != null) window.Owner = Owner;
        _details = window;
        try { window.ShowDialog(); }
        finally { _details = null; }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (RoomWrap == null) return;
        RenderRooms();
    }

    // ---------- Status pills (a permanent legend) ----------

    // The statuses a bed can have, in the order of the legend. Every one is always shown, even with a count of 0.
    private static readonly string[] BedStatuses = { "Available", "Occupied", "Reserved", "Maintenance", "Inactive" };
    private static readonly string[] RoomStatuses = { "Active", "Maintenance", "Inactive" };

    // A small picture for each status, so the status never depends on color alone (color-blind users, grey printouts).
    // Drawn as shapes, so they scale and take the status color in both themes.
    private static FrameworkElement MakeStatusIcon(string status, Brush brush, double size = 11)
    {
        var path = new System.Windows.Shapes.Path
        {
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0)
        };

        switch (status)
        {
            case "Available":   // a check mark
            case "Active":
                path.Data = Geometry.Parse("M 1,5.4 L 3.8,8.2 L 9,1.8");
                path.Stroke = brush;
                path.StrokeThickness = 1.8;
                path.StrokeStartLineCap = PenLineCap.Round;
                path.StrokeEndLineCap = PenLineCap.Round;
                path.StrokeLineJoin = PenLineJoin.Round;
                break;
            case "Occupied":    // a person
                path.Data = Geometry.Parse("M 5,0.8 A 2.1,2.1 0 1 1 4.99,0.8 Z M 1,9.6 C 1,6.9 2.8,5.8 5,5.8 C 7.2,5.8 9,6.9 9,9.6 Z");
                path.Fill = brush;
                break;
            case "Reserved":    // a clock
                path.Data = Geometry.Parse("M 5,0.9 A 4.1,4.1 0 1 1 4.99,0.9 Z M 5,2.8 L 5,5 L 6.8,6");
                path.Stroke = brush;
                path.StrokeThickness = 1.3;
                path.StrokeStartLineCap = PenLineCap.Round;
                path.StrokeEndLineCap = PenLineCap.Round;
                path.StrokeLineJoin = PenLineJoin.Round;
                break;
            case "Maintenance": // a wrench
                path.Data = Geometry.Parse("M 9.2,2.1 L 7.4,3.9 L 6.1,3.9 L 6.1,2.6 L 7.9,0.8 C 6.4,0.3 4.7,1.1 4.1,2.6 C 3.8,3.4 3.9,4.2 4.2,4.9 L 0.9,8.2 C 0.5,8.6 0.5,9.2 0.9,9.6 C 1.3,10 1.9,10 2.3,9.6 L 5.6,6.3 C 6.3,6.6 7.1,6.7 7.9,6.4 C 9.4,5.8 10.2,4.1 9.7,2.6 Z");
                path.Fill = brush;
                break;
            default:            // Inactive: pause bars
                path.Data = Geometry.Parse("M 2.2,1.5 L 4.2,1.5 L 4.2,8.5 L 2.2,8.5 Z M 5.8,1.5 L 7.8,1.5 L 7.8,8.5 L 5.8,8.5 Z");
                path.Fill = brush;
                break;
        }
        return path;
    }

    // What a status means, in words, for tooltips and the empty message.
    private static string NoBedsMessage(string status) => status switch
    {
        "Available" => "No beds are available right now.",
        "Occupied" => "No beds are occupied right now.",
        "Reserved" => "No beds are reserved right now.",
        "Maintenance" => "No beds under maintenance.",
        "Inactive" => "No inactive beds.",
        _ => "No beds."
    };

    private void RenderChips()
    {
        ChipPanel.Children.Clear();
        RoomChipPanel.Children.Clear();

        // The tick box says how many rooms and beds are hidden (beds inside a hidden room are not counted twice).
        ShowHiddenCheck.Content = RoomStatusRules.ShowHiddenLabel(
            _rooms.Count(r => r.IsArchived) + _rooms.Where(r => !r.IsArchived).Sum(r => r.Beds.Count(b => b.IsArchived)));

        var rooms = VisibleRooms().ToList();

        // Beds: All, then every status, always, in the same order. The counts are whole-house totals, so the legend
        // stays steady while you search or filter. A status nobody has is dimmed, but it can still be clicked.
        var beds = rooms.SelectMany(VisibleBeds).ToList();
        ChipPanel.Children.Add(MakePill("All", $"All  {beds.Count}", null, beds.Count, selected: _filter == "All",
            tooltip: "Show every bed.", onClick: () => { _filter = "All"; Render(); }));
        foreach (var status in BedStatuses)
        {
            var count = beds.Count(b => b.Status == status);
            var key = status;
            ChipPanel.Children.Add(MakePill(status, $"{status}  {count}", status, count, selected: _filter == status,
                tooltip: count == 0 ? NoBedsMessage(status) : $"Show only {status.ToLowerInvariant()} beds ({Fmt.Count(count, "bed")}). Select it again to show every bed.",
                onClick: () => { _filter = _filter == key ? "All" : key; Render(); }));
        }

        // Rooms: Active, Maintenance and Inactive.
        RoomChipPanel.Children.Add(MakePill("All", $"All  {rooms.Count}", null, rooms.Count, selected: _roomFilter == "All",
            tooltip: "Show every room.", onClick: () => { _roomFilter = "All"; Render(); }));
        foreach (var status in RoomStatuses)
        {
            var count = rooms.Count(r => r.Status == status);
            var key = status;
            RoomChipPanel.Children.Add(MakePill(status, $"{status}  {count}", status, count, selected: _roomFilter == status,
                tooltip: count == 0 ? $"No {RoomStatusRules.RoomWords(status)}." : $"Show only {RoomStatusRules.RoomWords(status)} ({Fmt.Count(count, "room")}). Select it again to show every room.",
                onClick: () => { _roomFilter = _roomFilter == key ? "All" : key; Render(); }));
        }
    }

    // One pill of the legend. 'status' is null for "All". A count of 0 dims the fill and the icon, but the words keep
    // their full color so they stay readable (contrast is checked against WCAG AA), and the pill still works.
    private Border MakePill(string key, string text, string? status, int count, bool selected, string tooltip, Action onClick)
    {
        // Rooms use two of the same looks: Active is green like Available, Inactive is grey like an inactive bed.
        var tone = status == null ? null : status == "Active" ? "Success" : ToneOf(status);
        var empty = status != null && count == 0;

        var content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (status != null)
        {
            var icon = MakeStatusIcon(status, Res(tone + "Brush"));
            if (empty) icon.Opacity = 0.55;
            content.Children.Add(icon);
        }
        content.Children.Add(new TextBlock
        {
            Text = text,
            FontSize = 13,
            FontWeight = empty ? FontWeights.Normal : FontWeights.SemiBold,
            Foreground = tone == null ? Res("AppTextBrush") : Res(tone + "Brush")
        });

        // Every pill has the same height and the same minimum width, in both legends, and selecting one does not change its
        // size: the border grows by 1 and the padding shrinks by 1, so the outside size stays the same.
        var border = selected ? 2 : 1;
        var pill = new Border
        {
            MinWidth = 136,
            Height = 32,
            Padding = new Thickness(13 - border, 0, 13 - border, 0),
            Margin = new Thickness(0, 2, 8, 2),
            CornerRadius = new CornerRadius(16),
            Cursor = Cursors.Hand,
            Focusable = true,
            BorderThickness = new Thickness(border),
            BorderBrush = selected ? Res("AppPrimaryBrush") : (empty ? Res("AppBorderBrush") : Brushes.Transparent),
            Background = tone == null ? Res("AppBackgroundBrush") : (empty ? Brushes.Transparent : Res(tone + "SoftBrush")),
            Child = content,
            ToolTip = tooltip
        };
        System.Windows.Automation.AutomationProperties.SetName(pill, $"{text.Replace("  ", ": ")}{(selected ? ", selected" : "")}");
        System.Windows.Automation.AutomationProperties.SetHelpText(pill, tooltip);

        pill.MouseLeftButtonUp += (_, _) => onClick();
        pill.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Space)
            {
                e.Handled = true;
                onClick();
            }
        };
        return pill;
    }

    private void ClearFilters()
    {
        _filter = "All";
        _roomFilter = "All";
        SearchBox.Text = "";   // this also redraws the rooms
        Render();
    }

    // ---------- Rooms ----------

    private void RenderRooms()
    {
        RoomWrap.Children.Clear();
        var query = SearchBox.Text.Trim();

        // Search, the bed status and the room status all apply at once. A room is listed only with the beds that
        // match, and only if at least one does; a floor is listed only if it has a room to show.
        var matches = VisibleRooms()
            .Where(r => query == "" || r.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                                    || FloorRules.Label(r.Floor).Contains(query, StringComparison.OrdinalIgnoreCase))
            .Where(r => _roomFilter == "All" || r.Status == _roomFilter)
            .Select(r =>
            {
                var visible = VisibleBeds(r);
                return (Room: r, Beds: _filter == "All" ? visible : visible.Where(b => b.Status == _filter).ToList());
            })
            .Where(x => _filter == "All" || x.Beds.Count > 0)
            .ToList();

        if (matches.Count == 0)
        {
            RoomWrap.Children.Add(MakeEmptyState());
            return;
        }

        // One heading per floor, with that floor's rooms wrapped underneath it.
        var floors = matches.GroupBy(x => x.Room.Floor ?? "")
                            .OrderBy(g => g.Key == "" ? null : g.Key, Comparer<string?>.Create(FloorRules.Compare));
        foreach (var floor in floors)
        {
            var items = floor.OrderBy(x => x.Room.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            RoomWrap.Children.Add(MakeFloorHeader(floor.Key == "" ? null : floor.Key, items));

            var wrap = new WrapPanel();
            foreach (var item in items)
                wrap.Children.Add(MakeRoomCard(item.Room, item.Beds));
            RoomWrap.Children.Add(wrap);
        }
    }

    // A friendly message instead of a blank page, saying why nothing is shown and how to get back.
    private FrameworkElement MakeEmptyState()
    {
        var anyFilter = _filter != "All" || _roomFilter != "All" || SearchBox.Text.Trim() != "";

        var rooms = VisibleRooms().ToList();

        string message;
        if (_rooms.Count == 0)
            message = "No rooms yet. Select Add room to create the first one.";
        else if (rooms.Count == 0)
            message = "All rooms are hidden. Tick Show hidden to see them.";
        else if (_filter != "All" && !rooms.SelectMany(VisibleBeds).Any(b => b.Status == _filter))
            message = NoBedsMessage(_filter);   // nobody has this status at all, so the search and room filter are not the reason
        else if (_roomFilter != "All" && !rooms.Any(r => r.Status == _roomFilter))
            message = $"No {RoomStatusRules.RoomWords(_roomFilter)}.";
        else
            message = "No rooms match your search and filters.";

        var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(4, 8, 0, 0) };
        panel.Children.Add(new TextBlock
        {
            Text = message,
            Style = (Style)FindResource("MutedText"),
            TextWrapping = TextWrapping.Wrap
        });

        if (anyFilter && rooms.Count > 0)
        {
            var clear = new Wpf.Ui.Controls.Button { Content = "Show all rooms and beds", Margin = new Thickness(0, 10, 0, 0) };
            clear.Click += (_, _) => ClearFilters();
            panel.Children.Add(clear);
        }
        return panel;
    }

    private FrameworkElement MakeFloorHeader(string? floor, List<(RoomInfo Room, List<BedInfo> Beds)> items)
    {
        // The counts follow the filter: the rooms and beds that are actually listed under this floor.
        var bedCount = items.Sum(x => x.Beds.Count);
        var summary = $"{items.Count} room{(items.Count == 1 ? "" : "s")}  -  {bedCount} bed{(bedCount == 1 ? "" : "s")}";
        if (_filter != "All") summary += $"  -  {_filter} only";
        if (floor == null) summary += "  -  edit these rooms to set their floor";

        var row = new DockPanel { Margin = new Thickness(2, 4, 0, 10), LastChildFill = true };
        row.Children.Add(new TextBlock
        {
            Text = FloorRules.Label(floor),
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = Res("AppTextBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0)
        });
        row.Children.Add(new TextBlock
        {
            Text = summary,
            Style = (Style)FindResource("MutedText"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0)
        });
        row.Children.Add(new Border
        {
            Height = 1,
            Background = Res("AppBorderBrush"),
            VerticalAlignment = VerticalAlignment.Center
        });
        return row;
    }

    // 'shownBeds' are the beds that match the status filter (all of them when it is "All").
    private Border MakeRoomCard(RoomInfo room, List<BedInfo> shownBeds)
    {
        var selected = room.Id == _roomId;

        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(new TextBlock
        {
            Text = room.Name,
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            Foreground = Res("AppTextBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 0, 8, 0)
        });

        // "2 beds  ·  1/2 occupied". With a bed filter on, it says how many of the room's beds are listed.
        var listedBeds = VisibleBeds(room);
        string countText;
        if (!room.IsActive)
            countText = "Inactive";
        else if (room.IsMaintenance)
            countText = "Under maintenance";
        else if (_filter != "All")
            countText = $"{shownBeds.Count} of {Fmt.Count(listedBeds.Count, "bed")}";
        else if (listedBeds.Count > 0)
            countText = $"{Fmt.Count(listedBeds.Count, "bed")}  ·  {listedBeds.Count(b => b.Status == "Occupied")}/{listedBeds.Count} occupied";
        else
            countText = Fmt.Count(0, "bed");
        if (room.IsArchived) countText += "  ·  Hidden";

        var count = new TextBlock
        {
            Text = countText,
            Style = (Style)FindResource("MutedText"),
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(count, 1);
        header.Children.Add(count);

        var chips = new WrapPanel { Margin = new Thickness(0, 12, 0, 4) };
        if (listedBeds.Count == 0)
            chips.Children.Add(new TextBlock
            {
                Text = "No beds yet",
                Style = (Style)FindResource("MutedText"),
                Margin = new Thickness(0, 0, 0, 8)
            });
        foreach (var bed in shownBeds)
            chips.Children.Add(MakeBedChip(bed));

        var stack = new StackPanel();
        stack.Children.Add(header);
        stack.Children.Add(chips);

        var card = new Border
        {
            Width = 270,
            Margin = new Thickness(0, 0, 16, 16),
            Padding = new Thickness(16),
            CornerRadius = new CornerRadius(10),
            Cursor = Cursors.Hand,
            Opacity = room.IsActive ? 1 : 0.65,
            Background = Res("AppSurfaceBrush"),
            BorderBrush = selected ? Res("AppPrimaryBrush") : Res("AppBorderBrush"),
            BorderThickness = new Thickness(selected ? 2 : 1),
            Child = stack
        };
        card.MouseLeftButtonUp += (_, _) => OpenDetails(room.Id);
        card.ToolTip = "Open this room: its beds, actions and who is staying here.";
        return card;
    }

    // A bed: a small status icon, then its name, on a tinted chip. The tooltip says the status in words.
    private static Border MakeBedChip(BedInfo bed)
    {
        var tone = ToneOf(bed.Status);
        var tip = bed.HasOverlap ? ClashWarnings.BedChipTip(bed.Label, bed.Status) : $"{bed.Label} - {bed.Status}";
        if (bed.IsArchived) tip += " (hidden)";

        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(MakeStatusIcon(bed.Status, Res(tone + "Brush")));
        content.Children.Add(new TextBlock
        {
            Text = bed.HasOverlap ? "⚠ " + bed.Label : bed.Label,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            FontStyle = bed.IsArchived ? FontStyles.Italic : FontStyles.Normal,   // a hidden bed (shown with Show hidden) is in italics
            MaxWidth = 190,   // long bed names ("Bunk Bed Bottom - R201") need room to show in full
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = Res(tone + "Brush")
        });

        var chip = new Border
        {
            Padding = new Thickness(10, 5, 10, 5),
            Margin = new Thickness(0, 0, 8, 8),
            CornerRadius = new CornerRadius(8),
            Background = Res(tone + "SoftBrush"),
            ToolTip = tip,
            Child = content,
            // An inactive bed is dimmed, not struck through (a line through a name looks like a mistake).
            // The text keeps its full color: dimming it further would fall below the readable contrast.
        };
        System.Windows.Automation.AutomationProperties.SetName(chip, tip);
        return chip;
    }

    // ---------- Room actions ----------

    private void AddRoom_Click(object sender, RoutedEventArgs e)
    {
        var values = FormDialog.Ask(Owner, "Add room", "Add room",
            new[] { ("Room name *", ""), ("Floor *", ""), ("Notes", "") },
            v =>
            {
                var name = v[0].Trim();
                if (name == "") return "Please enter a room name.";
                var floorError = FloorRules.Validate(v[1]);
                if (floorError != null) return floorError;
                var lower = name.ToLower();
                using var check = AppDb.Create();
                return check.Rooms.Any(r => r.RoomName.ToLower() == lower) ? "A room with that name already exists." : null;
            });
        if (values == null) return;

        using var db = AppDb.Create();
        var room = new Room { RoomName = values[0].Trim(), Floor = FloorRules.Normalize(values[1]), Notes = Blank(values[2]) };
        db.Rooms.Add(room);
        using (var tx = db.Database.BeginTransaction())
        {
            db.SaveChanges();   // gives the room its id
            AuditService.Record(db, "Room", room.Id, null, "Added", null, room.RoomName, "Room added");
            db.SaveChanges();
            tx.Commit();
        }

        Reload(room.Id);
    }

    internal void EditRoom_Click(object sender, RoutedEventArgs e)
    {
        var room = CurrentRoom;
        if (room == null) return;

        var values = FormDialog.Ask(Owner, "Edit room", "Save changes",
            new[] { ("Room name *", room.Name), ("Floor *", room.Floor ?? ""), ("Notes", room.Notes ?? "") },
            v =>
            {
                var name = v[0].Trim();
                if (name == "") return "Please enter a room name.";
                var floorError = FloorRules.Validate(v[1]);
                if (floorError != null) return floorError;
                var lower = name.ToLower();
                using var check = AppDb.Create();
                return check.Rooms.Any(r => r.RoomName.ToLower() == lower && r.Id != room.Id)
                                    ? "Another room already has that name." : null;
            });
        if (values == null) return;

        var changes = ConfirmWording.Changes(
            ("Room name", room.Name, values[0]),
            ("Floor", room.Floor, FloorRules.Normalize(values[1])),
            ("Notes", room.Notes, values[2]));
        if (changes.Count == 0) return;

        using var db = AppDb.Create();
        var entity = db.Rooms.Find(room.Id)!;
        void LogRoom(string field, string? before, string? after)
        {
            if ((before ?? "") != (after ?? ""))
                AuditService.Record(db, "Room", room.Id, null, field, before, after, "Room edited");
        }
        LogRoom("Room name", entity.RoomName, values[0].Trim());
        LogRoom("Floor", entity.Floor, FloorRules.Normalize(values[1]));
        LogRoom("Notes", entity.Notes, Blank(values[2]));
        entity.RoomName = values[0].Trim();
        entity.Floor = FloorRules.Normalize(values[1]);
        entity.Notes = Blank(values[2]);
        db.SaveChanges();

        Reload();
    }

    internal void ToggleRoom_Click(object sender, RoutedEventArgs e)
    {
        var room = CurrentRoom;
        if (room == null) return;

        using var db = AppDb.Create();

        if (room.IsActive && db.Occupancies.CurrentOrUpcoming().Any(o => o.Bed.RoomId == room.Id))
        {
            Say.Info("This room cannot be deactivated because it still has tenants or upcoming move-ins. Move them out first.");
            return;
        }


        var entity = db.Rooms.Find(room.Id)!;
        entity.IsActive = !room.IsActive;
        AuditService.Record(db, "Room", room.Id, null, entity.IsActive ? "Activated" : "Deactivated",
                            null, room.Name, entity.IsActive ? "Room activated" : "Room deactivated");
        db.SaveChanges();

        Reload();
    }

    // Does one change from RoomBedActions and saves it with its history entry, or shows why it could not be done.
    private bool Apply(Func<AppDbContext, string?> action)
    {
        using var db = AppDb.Create();
        var problem = action(db);
        if (problem != null)
        {
            Say.Info(problem);
            return false;
        }

        db.SaveChanges();   // the change and its history entry are saved together
        return true;
    }

    internal void StartRoomMaintenance_Click(object sender, RoutedEventArgs e)
    {
        var room = CurrentRoom;
        if (room == null) return;
        if (Apply(db => RoomBedActions.StartRoomMaintenance(db, room.Id))) Reload();
    }

    internal void EndRoomMaintenance_Click(object sender, RoutedEventArgs e)
    {
        var room = CurrentRoom;
        if (room == null) return;
        if (Apply(db => RoomBedActions.EndRoomMaintenance(db, room.Id))) Reload();
    }

    // Hiding keeps every record: it only tidies the list. The room is deactivated too.
    internal void HideRoom_Click(object sender, RoutedEventArgs e)
    {
        var room = CurrentRoom;
        if (room == null) return;

        // Checked first, so nobody confirms something that is then refused.
        using (var look = AppDb.Create())
        {
            var stays = look.Occupancies.CurrentOrUpcoming().Any(o => o.Bed.RoomId == room.Id);
            var blocked = RoomStatusRules.HideBlocked("room", room.Name, room.IsArchived, stays);
            if (blocked != null) { Say.Info(blocked); return; }
        }

        if (!ConfirmActionDialog.Ask(Owner, "Hide room", RoomStatusRules.HideRoomNote(room.Name, room.Beds.Count), "Hide room")) return;
        if (!Apply(db => RoomBedActions.HideRoom(db, room.Id))) return;

        // The selection must stay: the buttons of the room window (which stays open when "Show hidden" is ticked) act on it.
        // Clearing it here made every button in that window do nothing.
        var details = _details;
        Reload();
        if (!ShowHidden)
        {
            details?.Close();   // the room has left the list, so its window goes too
            _roomId = null;     // only now is nothing selected any more
            _bedId = null;
        }
    }

    internal void ShowRoom_Click(object sender, RoutedEventArgs e)
    {
        var room = CurrentRoom;
        if (room == null) return;
        if (Apply(db => RoomBedActions.ShowRoom(db, room.Id))) Reload();
    }

    // ---------- Bed actions ----------

    // "Room 101 / Bed A", for the change history.
    private string BedName(BedInfo bed) => $"{CurrentRoom?.Name} / {bed.Label}";

    internal void AddBed_Click(object sender, RoutedEventArgs e)
    {
        var room = CurrentRoom;
        if (room == null) return;
        if (!room.IsActive)
        {
            Say.Info("Beds cannot be added to an inactive room. Activate the room first.");
            return;
        }

        var values = FormDialog.Ask(Owner, $"Add bed to {room.Name}", "Add bed",
            new[] { ("Bed label *", ""), ("Monthly rent *", "") },
            v =>
            {
                var label = v[0].Trim();
                if (label == "") return "Please enter a bed label.";
                if (!TryMoney(v[1], out _)) return "Enter the monthly rent as a number.";
                using var check = AppDb.Create();
                return check.Beds.Any(b => b.RoomId == room.Id && b.BedLabel == label)
                    ? "This room already has a bed with that label." : null;
            });
        if (values == null) return;

        TryMoney(values[1], out var rate);

        using var db = AppDb.Create();
        var bed = new Bed { RoomId = room.Id, BedLabel = values[0].Trim(), MonthlyRate = MoneyRounding.Round(rate) };
        db.Beds.Add(bed);
        using (var tx = db.Database.BeginTransaction())
        {
            db.SaveChanges();   // gives the bed its id
            AuditService.Record(db, "Bed", bed.Id, null, "Added", null,
                $"{room.Name} / {bed.BedLabel}, rent {StayEditService.MoneyText(bed.MonthlyRate)}", "Bed added");
            db.SaveChanges();
            tx.Commit();
        }

        _bedId = bed.Id;
        Reload();
    }

    internal void EditBed_Click(object sender, RoutedEventArgs e)
    {
        var room = CurrentRoom;
        var bed = SelectedBed;
        if (room == null || bed == null) return;

        var values = FormDialog.Ask(Owner, $"Edit bed in {room.Name}", "Save changes",
            new[] { ("Bed label *", bed.Label), ("Monthly rent *", bed.Rate.ToString("0.##")) },
            v =>
            {
                var label = v[0].Trim();
                if (label == "") return "Please enter a bed label.";
                if (!TryMoney(v[1], out _)) return "Enter the monthly rent as a number.";
                using var check = AppDb.Create();
                return check.Beds.Any(b => b.RoomId == room.Id && b.BedLabel == label && b.Id != bed.Id)
                    ? "Another bed in this room has that label." : null;
            },
            note: "A new rent only applies to future move-ins. Tenants already staying keep the rent they agreed to.");
        if (values == null) return;

        TryMoney(values[1], out var rate);

        var changes = ConfirmWording.Changes(
            ("Bed label", bed.Label, values[0]),
            ("Monthly rent", Fmt.Peso(bed.Rate), Fmt.Peso(MoneyRounding.Round(rate))));
        if (changes.Count == 0) return;
        if (!ConfirmActionDialog.Ask(Owner, "Edit bed", ConfirmWording.EditBed(room.Name, bed.Label, changes))) return;

        // Rent control (RA 9653): raising the rent of a bed with a tenant in it asks first. Only asks; it goes into the history.
        if (!RentControlUi.AskForBed(Owner, bed.Id, bed.Rate, MoneyRounding.Round(rate), out var rentControlNote)) return;
        var bedReason = rentControlNote == "" ? "Bed edited" : "Bed edited. " + rentControlNote;

        using var db = AppDb.Create();
        var entity = db.Beds.Find(bed.Id)!;
        if (entity.BedLabel != values[0].Trim())
            AuditService.Record(db, "Bed", bed.Id, null, "Bed label", $"{room.Name} / {entity.BedLabel}",
                                $"{room.Name} / {values[0].Trim()}", "Bed edited");
        if (entity.MonthlyRate != MoneyRounding.Round(rate))
            AuditService.Record(db, "Bed", bed.Id, null, "Monthly rent", StayEditService.MoneyText(entity.MonthlyRate),
                                StayEditService.MoneyText(MoneyRounding.Round(rate)), bedReason);
        entity.BedLabel = values[0].Trim();
        entity.MonthlyRate = MoneyRounding.Round(rate);
        db.SaveChanges();

        Reload();
    }

    internal void DeactivateBed_Click(object sender, RoutedEventArgs e)
    {
        var bed = SelectedBed;
        if (bed == null) return;

        using var db = AppDb.Create();
        if (db.Occupancies.CurrentOrUpcoming().Any(o => o.BedId == bed.Id))
        {
            Say.Info("This bed cannot be deactivated because it has a tenant or an upcoming move-in. Move the tenant out first.");
            return;
        }


        var entity = db.Beds.Find(bed.Id)!;
        entity.IsActive = false;
        AuditService.Record(db, "Bed", bed.Id, null, "Deactivated", null, BedName(bed), "Bed deactivated");
        db.SaveChanges();
        Reload();
    }

    internal void HideBed_Click(object sender, RoutedEventArgs e)
    {
        var bed = SelectedBed;
        if (bed == null) return;

        using (var look = AppDb.Create())
        {
            var blocked = RoomStatusRules.HideBlocked("bed", BedName(bed), bed.IsArchived,
                look.Occupancies.CurrentOrUpcoming().Any(o => o.BedId == bed.Id));
            if (blocked != null) { Say.Info(blocked); return; }
        }

        if (!ConfirmActionDialog.Ask(Owner, "Hide bed", RoomStatusRules.HideBedNote(BedName(bed)), "Hide bed")) return;
        if (!Apply(db => RoomBedActions.HideBed(db, bed.Id))) return;

        if (!ShowHidden) _bedId = null;   // the bed has left the list
        Reload();
    }

    internal void ShowBed_Click(object sender, RoutedEventArgs e)
    {
        var bed = SelectedBed;
        if (bed == null) return;
        if (Apply(db => RoomBedActions.ShowBed(db, bed.Id))) Reload();
    }

    internal void ActivateBed_Click(object sender, RoutedEventArgs e)
    {
        var bed = SelectedBed;
        if (bed == null) return;

        using var db = AppDb.Create();

        var entity = db.Beds.Find(bed.Id)!;
        entity.IsActive = true;
        AuditService.Record(db, "Bed", bed.Id, null, "Activated", null, BedName(bed), "Bed activated");
        db.SaveChanges();
        Reload();
    }

    internal void StartMaintenance_Click(object sender, RoutedEventArgs e)
    {
        var bed = SelectedBed;
        if (bed == null) return;

        using var db = AppDb.Create();
        if (db.Occupancies.CurrentOrUpcoming().Any(o => o.BedId == bed.Id))
        {
            Say.Info("Maintenance cannot be started because this bed has a tenant or an upcoming move-in. Move the tenant out first.");
            return;
        }


        var entity = db.Beds.Find(bed.Id)!;
        entity.IsMaintenance = true;
        AuditService.Record(db, "Bed", bed.Id, null, "Maintenance started", null, BedName(bed), "Maintenance started");
        db.SaveChanges();
        Reload();
    }

    internal void EndMaintenance_Click(object sender, RoutedEventArgs e)
    {
        var bed = SelectedBed;
        if (bed == null) return;

        using var db = AppDb.Create();

        var entity = db.Beds.Find(bed.Id)!;
        entity.IsMaintenance = false;
        AuditService.Record(db, "Bed", bed.Id, null, "Maintenance ended", null, BedName(bed), "Maintenance ended");
        db.SaveChanges();
        Reload();
    }
}