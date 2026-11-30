using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Nexabode.Models;
using Nexabode.Services;

namespace Nexabode.Views;

// One choice in a bed list.
public class BedChoice
{
    public int Id { get; set; }
    public string Display { get; set; } = "";           // the line in the list, under its floor heading
    public string SelectedDisplay { get; set; } = "";   // the same line with the floor in front, shown once chosen
    public string FloorLabel { get; set; } = "";        // the heading it is listed under
    public decimal Rate { get; set; }
    public bool IsFree { get; set; } = true;            // nothing booked on it, so it is the one to suggest first

    // 'note' goes at the end of the line, for example "  - occupied (no move-out date)".
    public static BedChoice From(Bed bed, string note = "", bool isFree = true)
    {
        var line = $"{bed.Room.RoomName} - {bed.BedLabel}  ({Fmt.Peso(bed.MonthlyRate)}){note}";
        var floor = FloorRules.Label(bed.Room.Floor);
        return new BedChoice
        {
            Id = bed.Id,
            Rate = bed.MonthlyRate,
            Display = line,
            FloorLabel = floor,
            SelectedDisplay = FloorRules.Normalize(bed.Room.Floor) == null ? line : $"{floor}  ·  {line}",
            IsFree = isFree
        };
    }
}

// Fills a bed ComboBox so the Move in and Edit stay windows list beds the same way: grouped under a heading
// for each floor, floors in order, rooms in order inside each floor.
public static class BedPicker
{
    // 'beds' must already be in order (see BedListRules.Order); the headings follow that order.
    public static void Fill(ComboBox combo, List<BedChoice> beds)
    {
        var view = new ListCollectionView(beds);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(BedChoice.FloorLabel)));

        combo.GroupStyle.Clear();
        combo.GroupStyle.Add((GroupStyle)Application.Current.FindResource("BedGroupStyle"));
        combo.ItemTemplate = (DataTemplate)Application.Current.FindResource("BedChoiceTemplate");
        System.Windows.Controls.TextSearch.SetTextPath(combo, nameof(BedChoice.Display));
        combo.MaxDropDownHeight = 340;
        combo.ItemsSource = view;
    }
}
