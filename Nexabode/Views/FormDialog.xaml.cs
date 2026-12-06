using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace Nexabode.Views;

public partial class FormDialog : Window
{
    // One entry per field: the value as typed or chosen. Fields with a list of choices are drop-downs.
    private readonly List<(FrameworkElement Input, Func<string> Read)> _inputs = new();
    private readonly Func<string[], string?>? _validate;
    private string[]? _result;

    private FormDialog(string title, string okText, (string Label, string Value)[] fields,
                       Func<string[], string?>? validate, string? note, string[]?[]? choices, bool[]? dates, DateTime? latestDate)
    {
        InitializeComponent();
        _validate = validate;
        Title = title;
        TitleText.Text = title;
        OkButton.Content = okText;

        if (!string.IsNullOrWhiteSpace(note))
        {
            NoteText.Text = note;
            NoteText.Visibility = Visibility.Visible;
        }

        var anyRequired = false;
        for (var i = 0; i < fields.Length; i++)
        {
            var (rawLabel, value) = fields[i];

            // A label that ends with " *" marks a required field: the asterisk is drawn in red, and the field is
            // announced as required to screen readers. The name used for the field everywhere else has no asterisk.
            var required = rawLabel.EndsWith(" *", StringComparison.Ordinal);
            var label = required ? rawLabel[..^2] : rawLabel;
            anyRequired |= required;

            FieldPanel.Children.Add(new Nexabode.Controls.FieldLabel
            {
                Label = label,
                Required = required,
                Style = (Style)FindResource("MutedText"),
                Margin = new Thickness(0, 0, 0, 4)
            });

            var options = choices != null && i < choices.Length ? choices[i] : null;
            if (options is { Length: > 0 })
            {
                // A fixed list of choices: pick one, it can't be typed.
                var combo = new ComboBox
                {
                    ItemsSource = options,
                    SelectedItem = options.FirstOrDefault(o => string.Equals(o, value, StringComparison.OrdinalIgnoreCase))
                                   ?? options[0],
                    Margin = new Thickness(0, 0, 0, 12),
                    HorizontalAlignment = HorizontalAlignment.Stretch
                };
                System.Windows.Automation.AutomationProperties.SetName(combo, label);
                if (required) System.Windows.Automation.AutomationProperties.SetIsRequiredForForm(combo, true);
                _inputs.Add((combo, () => combo.SelectedItem as string ?? ""));
                FieldPanel.Children.Add(combo);
            }
            else if (dates != null && i < dates.Length && dates[i])
            {
                // A date: pick it from the calendar (the box can't be typed in). The value is handed back as "yyyy-MM-dd",
                // or "" when the date box is empty, so the checks of each form work as before.
                var picker = new DatePicker
                {
                    SelectedDate = DateTime.TryParseExact(value.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                                                          DateTimeStyles.None, out var parsed) ? (DateTime?)parsed : null,
                    Margin = new Thickness(0, 0, 0, 12),
                    HorizontalAlignment = HorizontalAlignment.Stretch
                };
                if (latestDate != null) picker.DisplayDateEnd = latestDate;   // later days are greyed out in the calendar
                System.Windows.Automation.AutomationProperties.SetName(picker, label);
                if (required) System.Windows.Automation.AutomationProperties.SetIsRequiredForForm(picker, true);
                _inputs.Add((picker, () => picker.SelectedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? ""));
                FieldPanel.Children.Add(picker);
            }
            else
            {
                var box = new Wpf.Ui.Controls.TextBox { Text = value, Margin = new Thickness(0, 0, 0, 12) };
                System.Windows.Automation.AutomationProperties.SetName(box, label);
                if (required) System.Windows.Automation.AutomationProperties.SetIsRequiredForForm(box, true);
                _inputs.Add((box, () => box.Text));
                FieldPanel.Children.Add(box);
            }
        }

        RequiredNote.Visibility = anyRequired ? Visibility.Visible : Visibility.Collapsed;

        Loaded += (_, _) =>
        {
            if (_inputs.Count == 0) return;
            var first = _inputs[0].Input;
            first.Focus();
            if (first is Wpf.Ui.Controls.TextBox tb) tb.SelectAll();
        };
    }

    // Shows the form. Returns the typed or chosen values, or null if the user cancelled.
    // 'validate' returns an error message to keep the form open, or null when the values are fine.
    // 'choices' (optional) lines up with 'fields': where an entry is a list, that field is a drop-down
    // of those options instead of a box to type in.
    // 'dates' (optional) also lines up with 'fields': where it is true, the field is a date picker with a calendar.
    // 'latestDate' (optional) is the last day the calendar offers, for a form where a date in the future makes no sense.
    public static string[]? Ask(Window? owner, string title, string okText,
                                (string Label, string Value)[] fields,
                                Func<string[], string?>? validate = null, string? note = null,
                                string[]?[]? choices = null, bool[]? dates = null, DateTime? latestDate = null)
    {
        var dialog = new FormDialog(title, okText, fields, validate, note, choices, dates, latestDate);
        if (owner != null) dialog.Owner = owner;
        return dialog.ShowDialog() == true ? dialog._result : null;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        var values = _inputs.Select(i => i.Read()).ToArray();
        var error = _validate?.Invoke(values);
        if (error != null)
        {
            ErrorText.Text = error;
            ErrorText.Visibility = Visibility.Visible;
            return;
        }

        _result = values;
        DialogResult = true;
    }
}
