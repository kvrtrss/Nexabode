using System.Text;
using System.Text.RegularExpressions;

namespace Nexabode.Services;

// What a checked phone number (or emergency contact) came to: the standard form to store, or why it was refused.
public sealed record PhoneResult(bool Ok, string Value, string? Error);

// Philippine phone numbers in their standard form. No database or screens in here, so it can be tested on its own.
//
//   Mobile:                 0917 555 0102        +63 917 555 0102
//   Metro Manila landline:  (02) 8123 4567       +63 2 8123 4567
//   Provincial landline:    (032) 123 4567       +63 32 123 4567
//
// FormatLive is what the box does while the person types: it adds the spaces and brackets, adds the 0 in front, turns a
// number that starts with 63 into +63, refuses digits that cannot start a Philippine number, and stops at the right
// length. So a wrong number cannot be typed in the first place. Parse is the last check when the form is saved.
public static class PhoneRules
{
    public const int ContactMaxLength = 20;      // "+63 917 555 0102" is 16 characters; nothing longer is a phone number
    public const int EmergencyMaxLength = 80;    // a name and a number
    public const int NameMaxLength = 60;

    private static readonly Regex[] Complete =
    {
        new(@"^09\d\d \d{3} \d{4}$", RegexOptions.Compiled),            // 0917 555 0102
        new(@"^\(02\) \d{4} \d{4}$", RegexOptions.Compiled),            // (02) 8123 4567
        new(@"^\(0[3-8]\d\) \d{3} \d{4}$", RegexOptions.Compiled),      // (032) 123 4567
        new(@"^\+63 9\d\d \d{3} \d{4}$", RegexOptions.Compiled),        // +63 917 555 0102
        new(@"^\+63 2 \d{4} \d{4}$", RegexOptions.Compiled),            // +63 2 8123 4567
        new(@"^\+63 [3-8]\d \d{3} \d{4}$", RegexOptions.Compiled)       // +63 32 123 4567
    };

    public static bool IsAllowedChar(char c) => char.IsAsciiDigit(c) || c is ' ' or '+' or '-' or '(' or ')' or '.';

    // Takes out anything a phone number cannot hold and cuts it to the limit. For pasting.
    public static string Sanitize(string? text, int maxLength = ContactMaxLength)
    {
        var clean = new string((text ?? "").Where(IsAllowedChar).ToArray());
        return clean.Length > maxLength ? clean[..maxLength] : clean;
    }

    // Only the digits.
    public static string Digits(string? text) => new((text ?? "").Where(char.IsAsciiDigit).ToArray());

    // For searching: the same number is found however it is written. 0917 555 0102 and +63 917 555 0102 give the same key.
    public static string SearchKey(string? text)
    {
        var d = Digits(text);
        if (d.StartsWith("63") && d.Length >= 10) return d[2..];
        if (d.StartsWith('0')) return d[1..];
        return d;
    }

    private static string Group(string digits, params int[] sizes)
    {
        var parts = new List<string>();
        var at = 0;
        foreach (var size in sizes)
        {
            if (at >= digits.Length) break;
            parts.Add(digits.Substring(at, Math.Min(size, digits.Length - at)));
            at += size;
        }
        return string.Join(" ", parts);
    }

    private static string Cap(string digits, int max) => digits.Length > max ? digits[..max] : digits;

    // The number as it should look after the last key that was pressed. Always safe to call again on its own result.
    public static string FormatLive(string? raw)
    {
        var chars = (raw ?? "").Where(c => char.IsAsciiDigit(c) || c == '+').ToList();
        var plus = chars.Count > 0 && chars[0] == '+';
        var digits = new string(chars.Where(char.IsAsciiDigit).ToArray());

        if (digits.Length == 0) return plus ? "+" : "";

        // A number that starts with 63 (written without the +) is the same as +63.
        if (!plus && digits[0] == '6') plus = true;

        if (plus)
        {
            if (digits[0] != '6') return "+";                                  // only the Philippines (+63)
            if (digits.Length >= 2 && digits[1] != '3') digits = digits[..1];
            if (digits.Length < 2) return "+" + digits;

            var rest = digits[2..];
            if (rest.Length == 0) return "+63";

            switch (rest[0])
            {
                case '9':                                                      // mobile: +63 917 555 0102
                    return "+63 " + Group(Cap(rest, 10), 3, 3, 4);
                case '2':                                                      // Metro Manila: +63 2 8123 4567
                    rest = Cap(rest, 9);
                    return rest.Length == 1 ? "+63 2" : "+63 2 " + Group(rest[1..], 4, 4);
                case >= '3' and <= '8':                                        // provincial: +63 32 123 4567
                    rest = Cap(rest, 9);
                    return rest.Length <= 2 ? "+63 " + rest : $"+63 {rest[..2]} " + Group(rest[2..], 3, 4);
                default:
                    return "+63";                                              // 0 or 1 cannot follow +63
            }
        }

        // Local numbers start with 0. A 9 (or 2 to 8) typed first gets its 0 added; a 1 cannot start a number.
        if (digits[0] == '1') return "";
        if (digits[0] != '0') digits = "0" + digits;
        if (digits.Length >= 2 && digits[1] is '0' or '1') digits = digits[..1];
        if (digits.Length == 1) return "0";

        switch (digits[1])
        {
            case '9':                                                          // mobile: 0917 555 0102
                return Group(Cap(digits, 11), 4, 3, 4);
            case '2':                                                          // Metro Manila: (02) 8123 4567
                digits = Cap(digits, 10);
                return digits.Length <= 2 ? digits : "(02) " + Group(digits[2..], 4, 4);
            default:                                                           // provincial: (032) 123 4567
                digits = Cap(digits, 10);
                return digits.Length <= 3 ? digits : $"({digits[..3]}) " + Group(digits[3..], 3, 4);
        }
    }

    // The last check, when the form is saved. An empty entry is fine (the field is optional).
    public static PhoneResult Parse(string? input)
    {
        var text = (input ?? "").Trim();
        if (text.Length == 0) return new PhoneResult(true, "", null);

        if (text.Any(c => !IsAllowedChar(c))) return new PhoneResult(false, text, "Use numbers only.");

        var formatted = FormatLive(text);

        // Digits the live format had to drop (too many, or ones that cannot be in a Philippine number) mean a wrong number.
        // The live format may add one digit: the 0 in front of a number typed as 917 555 0102.
        var typed = Digits(text);
        var plus = text.StartsWith('+');
        var added = !plus && typed.Length > 0 && typed[0] is not ('0' or '6') ? 1 : 0;
        if (typed.Length == 0 || Digits(formatted).Length - added < typed.Length)
            return new PhoneResult(false, text, "That is not a valid Philippine number.");

        if (!Complete.Any(r => r.IsMatch(formatted)))
            return new PhoneResult(false, text, "That number is not complete.");

        return new PhoneResult(true, formatted, null);
    }
}

// The emergency contact: a name and a number ("Maria Santos, 0917 555 0102"). The number follows the same rules as any
// other number; the name may only hold what a name holds.
public static class EmergencyContactRules
{
    private static bool IsNameChar(char c) => char.IsLetter(c) || c is ' ' or '.' or '\'' or '’' or '-';

    // Where the number begins: its first digit or +, or the bracket in front of it, as in "(02) 8123 4567". -1 if there is none.
    private static int NumberStart(string text)
    {
        var start = text.IndexOfAny("0123456789+".ToCharArray());
        return start > 0 && text[start - 1] == '(' ? start - 1 : start;
    }

    // While typing: the name stays as typed (letters and a few marks only), and from the first digit on, the number
    // is put in its standard form after a comma.
    public static string FormatLive(string? raw)
    {
        var text = raw ?? "";
        var start = NumberStart(text);

        var namePart = start < 0 ? text : text[..start];
        var name = new string(namePart.Where(IsNameChar).ToArray());
        name = Regex.Replace(name, @" {2,}", " ").TrimStart();
        if (name.Length > PhoneRules.NameMaxLength) name = name[..PhoneRules.NameMaxLength];

        if (start < 0) return name;

        var number = PhoneRules.FormatLive(text[start..]);
        name = name.TrimEnd(' ', '-');
        return name.Length == 0 ? number : $"{name}, {number}";
    }

    public static PhoneResult Parse(string? input)
    {
        var text = (input ?? "").Trim();
        if (text.Length == 0) return new PhoneResult(true, "", null);

        var start = NumberStart(text);
        if (start < 0) return new PhoneResult(false, text, "Add the contact's number.");

        var name = text[..start].Trim(' ', ',', ';', ':', '-', '–', '—');
        if (name.Length > 0 && (!name.All(IsNameChar) || !char.IsLetter(name[0]) || name.Length > PhoneRules.NameMaxLength))
            return new PhoneResult(false, text, "The name can only have letters.");

        var phone = PhoneRules.Parse(text[start..]);
        if (!phone.Ok) return phone;

        name = Regex.Replace(name, @"\s+", " ");
        return new PhoneResult(true, name.Length == 0 ? phone.Value : $"{name}, {phone.Value}", null);
    }
}
