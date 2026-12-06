using System.Windows;
using Nexabode.Services;

namespace Nexabode.Views;

// What the tenant form holds. Text as typed or chosen; nothing is trimmed or checked here.
public class TenantValues
{
    public string FullName { get; set; } = "";
    public string Gender { get; set; } = GenderRules.NotSet;
    public string Contact { get; set; } = "";
    public string EmergencyContact { get; set; } = "";
    public string SchoolOrWork { get; set; } = "";
    public string Notes { get; set; } = "";
}

// The window for Add tenant and Edit tenant. It is laid out like Edit stay (same width, title, labels, red message
// banner and buttons) so tenant, stay and deposit windows all look alike.
public partial class TenantDialog : Window
{
    private readonly Func<TenantValues, string?>? _validate;
    private readonly string _originalContact;      // numbers saved before this version are only checked when they are changed
    private readonly string _originalEmergency;
    private TenantValues? _result;

    private TenantDialog(string title, string okText, string? editing, TenantValues current,
                         Func<TenantValues, string?>? validate)
    {
        InitializeComponent();
        _validate = validate;
        _originalContact = (current.Contact ?? "").Trim();
        _originalEmergency = (current.EmergencyContact ?? "").Trim();

        // Pasting keeps only what a phone number can hold.
        DataObject.AddPastingHandler(ContactBox, ContactBox_Pasting);

        Title = title;
        TitleText.Text = title;
        OkButton.Content = okText;

        if (!string.IsNullOrWhiteSpace(editing))
        {
            NoteText.Text = $"You are changing the record of {editing}.";
            NoteText.Visibility = Visibility.Visible;
        }

        GenderCombo.ItemsSource = GenderRules.Choices;
        GenderCombo.SelectedItem = GenderRules.Choices.FirstOrDefault(
            c => string.Equals(c, current.Gender, StringComparison.OrdinalIgnoreCase)) ?? GenderRules.NotSet;

        NameBox.Text = current.FullName;

        // Numbers saved before the live format existed are shown exactly as they are saved (they are only formatted
        // when the person changes them).
        _masking = true;
        ContactBox.Text = current.Contact;
        EmergencyBox.Text = current.EmergencyContact;
        _masking = false;
        SchoolBox.Text = current.SchoolOrWork;
        NotesBox.Text = current.Notes;

        System.Windows.Automation.AutomationProperties.SetName(NameBox, "Full name");
        System.Windows.Automation.AutomationProperties.SetName(GenderCombo, "Gender");
        System.Windows.Automation.AutomationProperties.SetName(ContactBox, "Contact number");
        System.Windows.Automation.AutomationProperties.SetName(EmergencyBox, "Emergency contact");
        System.Windows.Automation.AutomationProperties.SetName(SchoolBox, "School or work");
        System.Windows.Automation.AutomationProperties.SetName(NotesBox, "Notes");

        Loaded += (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
        };
    }

    // Shows the form. Returns the confirmed values, or null if the administrator cancelled.
    // 'validate' returns an error message to keep the window open, or null when the values are fine.
    // 'editing' is the tenant's name when editing (shown as a note), or null when adding.
    public static TenantValues? Ask(Window? owner, string title, string okText, string? editing,
                                    TenantValues current, Func<TenantValues, string?>? validate = null)
    {
        var dialog = new TenantDialog(title, okText, editing, current, validate);
        if (owner != null) dialog.Owner = owner;
        return dialog.ShowDialog() == true ? dialog._result : null;
    }

    // ---------- Phone numbers ----------
    // The boxes put the number in its standard form while it is typed (spaces and brackets, the 0 in front, +63, and the
    // right length), so a wrong number cannot be entered. See PhoneRules.

    private bool _masking;   // true while a box is being changed by the program, so the change is not formatted again

    // The contact box takes digits and a + only.
    private void Contact_PreviewTextInput(object sender, System.Windows.Input.TextCompositionEventArgs e) =>
        e.Handled = e.Text.Any(c => !(char.IsAsciiDigit(c) || c == '+'));

    // The emergency contact takes a name (letters and a few marks) and then a number.
    private void Emergency_PreviewTextInput(object sender, System.Windows.Input.TextCompositionEventArgs e) =>
        e.Handled = e.Text.Any(c => !(char.IsLetter(c) || char.IsAsciiDigit(c) || c is ' ' or '+' or '(' or ')' or '.' or '\'' or '’' or '-' or ','));

    private void ContactBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) => ApplyMask(ContactBox, PhoneRules.FormatLive);

    private void EmergencyBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) => ApplyMask(EmergencyBox, EmergencyContactRules.FormatLive);

    // Letters, digits and + count as "typed"; spaces, brackets and commas are added by the mask.
    private static bool IsTyped(char c) => char.IsLetterOrDigit(c) || c is '+' or '.' or '\'' or '’' or '-';

    private void ApplyMask(System.Windows.Controls.TextBox box, Func<string?, string> format)
    {
        if (_masking) return;

        var old = box.Text;
        var shown = format(old);
        if (shown == old) return;

        var caret = Math.Min(box.CaretIndex, old.Length);
        var atEnd = caret >= old.Length;
        var typedBefore = old[..caret].Count(IsTyped);

        _masking = true;
        try
        {
            box.Text = shown;

            // At the end, stay at the end. Elsewhere, stay after the same typed characters.
            var position = shown.Length;
            if (!atEnd)
            {
                var seen = 0;
                position = 0;
                while (position < shown.Length && seen < typedBefore)
                {
                    if (IsTyped(shown[position])) seen++;
                    position++;
                }
            }
            box.CaretIndex = position;
        }
        finally
        {
            _masking = false;
        }
    }

    // Pasting keeps only what a phone number can hold; the mask then shapes it.
    private void ContactBox_Pasting(object sender, DataObjectPastingEventArgs e)
    {
        if (e.DataObject.GetData(DataFormats.UnicodeText) is string text)
            e.DataObject = new DataObject(DataFormats.UnicodeText, PhoneRules.Sanitize(text, 40));
        else
            e.CancelCommand();
    }

    private void ShowError(string message, System.Windows.Controls.Control field)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
        field.Focus();
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Visibility = Visibility.Collapsed;

        // The numbers are saved in the standard form. A number saved by an older version that is left as it is passes through.
        var contact = ContactBox.Text.Trim();
        if (contact != _originalContact)
        {
            var phone = PhoneRules.Parse(contact);
            if (!phone.Ok) { ShowError("Contact number: " + phone.Error, ContactBox); return; }
            contact = phone.Value;
        }

        var emergency = EmergencyBox.Text.Trim();
        if (emergency != _originalEmergency)
        {
            var parsed = EmergencyContactRules.Parse(emergency);
            if (!parsed.Ok) { ShowError("Emergency contact: " + parsed.Error, EmergencyBox); return; }
            emergency = parsed.Value;
        }

        var values = new TenantValues
        {
            FullName = NameBox.Text,
            Gender = GenderCombo.SelectedItem as string ?? GenderRules.NotSet,
            Contact = contact,
            EmergencyContact = emergency,
            SchoolOrWork = SchoolBox.Text,
            Notes = NotesBox.Text
        };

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
