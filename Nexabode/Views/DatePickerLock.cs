using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Nexabode.Views;

// Every date box in Nexabode is picked from the calendar, never typed. Typed dates were easy to get wrong (a wrong
// format, a half-typed date, a date that looks right but is read another way), and the calendar is always there.
//
// One place, so a new date picker needs nothing extra. When a DatePicker loads, its text box is made read-only, and
// pressing anywhere on the box opens the calendar (not only the small calendar button). From the keyboard, Space or F4
// opens it too.
//
// A date that may be left empty can be cleared with Delete or Backspace once it is marked with SetAllowClear.
public static class DatePickerLock
{
    public static readonly DependencyProperty AllowClearProperty =
        DependencyProperty.RegisterAttached("AllowClear", typeof(bool), typeof(DatePickerLock), new PropertyMetadata(false));

    public static void SetAllowClear(DependencyObject element, bool value) => element.SetValue(AllowClearProperty, value);
    public static bool GetAllowClear(DependencyObject element) => (bool)element.GetValue(AllowClearProperty);

    private sealed class State
    {
        public TextBox? Box;               // the text box the handlers below were added to
        public bool CalendarHooked;
        public long ClosedAt;              // when the calendar last closed (Environment.TickCount64)
        public bool PressedOnBox;          // the left button went down on the box and has not been released
        public bool WasOpenAtPress;        // the calendar was open (or had only just closed) when it went down
    }

    private static readonly ConditionalWeakTable<DatePicker, State> States = new();

    // Call once when the app starts.
    public static void Register() =>
        EventManager.RegisterClassHandler(typeof(DatePicker), FrameworkElement.LoadedEvent,
            new RoutedEventHandler(OnLoaded));

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not DatePicker picker) return;

        picker.ApplyTemplate();
        var box = FindBox(picker);
        if (box == null) return;

        // Loaded can happen more than once (for example when a page is shown again), so all of this is safe to repeat.
        box.IsReadOnly = true;
        box.Cursor = Cursors.Hand;

        var state = States.GetOrCreateValue(picker);
        if (!state.CalendarHooked)
        {
            state.CalendarHooked = true;
            picker.CalendarClosed += (_, _) => state.ClosedAt = Environment.TickCount64;
        }

        if (ReferenceEquals(state.Box, box)) return;
        state.Box = box;

        // The calendar opens when the button is released, like a normal click (and like the small calendar button).
        // Opening it on press made it close again at once, because the calendar closes itself when the button is
        // released outside it, so a quick click did nothing and only a long press seemed to work.
        box.PreviewMouseLeftButtonDown += (_, args) =>
        {
            if (!picker.IsEnabled) return;
            args.Handled = true;   // no caret and no text selection: the box is for looking at, the calendar is for choosing
            box.Focus();
            state.PressedOnBox = true;
            // Pressing outside an open calendar closes it first, so "open" also means "closed a moment ago".
            state.WasOpenAtPress = picker.IsDropDownOpen || Environment.TickCount64 - state.ClosedAt < 400;
        };

        box.PreviewMouseLeftButtonUp += (_, args) =>
        {
            if (!state.PressedOnBox) return;
            state.PressedOnBox = false;
            args.Handled = true;
            if (!picker.IsEnabled) return;

            // A press that found the calendar open only closes it; it does not open it again.
            if (state.WasOpenAtPress) picker.IsDropDownOpen = false;
            else picker.IsDropDownOpen = true;
        };

        box.PreviewKeyDown += (_, args) =>
        {
            if (!picker.IsEnabled) return;

            if (args.Key is Key.Space or Key.F4)
            {
                args.Handled = true;
                Toggle(picker);
            }
            else if ((args.Key is Key.Delete or Key.Back) && GetAllowClear(picker))
            {
                args.Handled = true;
                picker.SelectedDate = null;
            }
        };
    }

    // From the keyboard: Space or F4 opens the calendar, and closes it again if it is open.
    private static void Toggle(DatePicker picker)
    {
        if (picker.IsDropDownOpen)
        {
            picker.IsDropDownOpen = false;
            return;
        }

        picker.IsDropDownOpen = true;
    }

    private static TextBox? FindBox(DatePicker picker) =>
        picker.Template?.FindName("PART_TextBox", picker) as TextBox ?? FindDescendant<TextBox>(picker);

    private static T? FindDescendant<T>(DependencyObject parent) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) return match;
            if (FindDescendant<T>(child) is { } deeper) return deeper;
        }
        return null;
    }
}
