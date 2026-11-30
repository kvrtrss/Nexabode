using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Nexabode.Services;

// Two rules for how every table reacts to the mouse.
//
// 1. Pressing on a row and dragging over other rows does not select them. Before, a drag across rows selected every row
//    it passed (and opened each one's details). A click, Ctrl+click and Shift+click still select as usual.
// 2. Details that open under a selected row (Payments, Billing Charges, Utility Bills) open only when exactly one row is
//    selected. With several rows selected (to archive them, for example) none of them opens.
public static class GridInteraction
{
    private sealed class State
    {
        public bool PressedInRow;   // the left button went down on a row and has not been released
        public bool DetailsHooked;
    }

    private static readonly ConditionalWeakTable<DataGrid, State> States = new();

    public static void Register()
    {
        EventManager.RegisterClassHandler(typeof(DataGrid), UIElement.PreviewMouseLeftButtonDownEvent,
            new MouseButtonEventHandler(OnPreviewMouseDown));
        EventManager.RegisterClassHandler(typeof(DataGrid), UIElement.PreviewMouseLeftButtonUpEvent,
            new MouseButtonEventHandler(OnPreviewMouseUp));
        EventManager.RegisterClassHandler(typeof(DataGrid), UIElement.PreviewMouseMoveEvent,
            new MouseEventHandler(OnPreviewMouseMove));
        EventManager.RegisterClassHandler(typeof(DataGrid), FrameworkElement.LoadedEvent,
            new RoutedEventHandler(OnLoaded));
    }

    // ---------- 1. Dragging over rows ----------

    private static bool IsInsideRow(DependencyObject? from)
    {
        while (from != null)
        {
            if (from is DataGridRow) return true;
            if (from is DataGrid) return false;
            from = from is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
                ? System.Windows.Media.VisualTreeHelper.GetParent(from)
                : LogicalTreeHelper.GetParent(from);
        }
        return false;
    }

    private static void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DataGrid grid) return;
        // Only a press on a row counts. A press on a column header (to resize it) or on a scroll bar is left alone.
        States.GetOrCreateValue(grid).PressedInRow = IsInsideRow(e.OriginalSource as DependencyObject);
    }

    private static void OnPreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is DataGrid grid) States.GetOrCreateValue(grid).PressedInRow = false;
    }

    private static void OnPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (sender is not DataGrid grid) return;

        var state = States.GetOrCreateValue(grid);
        if (!state.PressedInRow) return;

        if (e.LeftButton != MouseButtonState.Pressed)
        {
            state.PressedInRow = false;   // the button was released outside the table
            return;
        }

        e.Handled = true;   // the pointer is dragging over rows: do not extend the selection
    }

    // ---------- 2. Details under a row: only for a single selected row ----------

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not DataGrid grid || grid.RowDetailsTemplate == null) return;

        var state = States.GetOrCreateValue(grid);
        if (state.DetailsHooked) return;
        state.DetailsHooked = true;

        grid.RowDetailsVisibilityMode = DataGridRowDetailsVisibilityMode.Collapsed;
        grid.SelectionChanged += (_, _) => UpdateDetails(grid);
        grid.LoadingRow += (_, args) => SetDetails(grid, args.Row);
        UpdateDetails(grid);
    }

    private static void SetDetails(DataGrid grid, DataGridRow row) =>
        row.DetailsVisibility = grid.SelectedItems.Count == 1 && row.IsSelected
            ? Visibility.Visible
            : Visibility.Collapsed;

    private static void UpdateDetails(DataGrid grid)
    {
        foreach (var item in grid.Items)
            if (grid.ItemContainerGenerator.ContainerFromItem(item) is DataGridRow row)
                SetDetails(grid, row);
    }
}
