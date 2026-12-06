namespace Nexabode.Services;

// The words of the daily Windows pop-up. Plain logic with no Windows parts, so it can be tested on its own.
public sealed record DesktopReminder(string Title, string Body);

public static class DesktopReminderRules
{
    public const string PopupTitle = "Nexabode reminders";
    private const int MaxBodyLength = 250;   // a Windows pop-up holds about 255 characters

    // One pop-up for the whole day, one short line for each kind of thing, worst first.
    // Returns null when there is nothing to say, so a quiet day shows nothing.
    public static DesktopReminder? Build(IEnumerable<Notice> notices, DateOnly today)
    {
        var all = notices.Where(n => !n.IsTip).ToList();
        var lines = new List<string>();

        AddLine(lines, all.Where(n => n.Category == "Overdue").ToList(),
            n => $"{n} tenants have overdue payments");
        AddLine(lines, all.Where(n => n.Category == "Due today").ToList(),
            n => $"{n} tenants have payments due today");
        AddLine(lines, all.Where(n => n.Category is "MOVE-IN" or "MOVE-OUT" && n.Date == today).ToList(),
            n => $"{n} move-ins and move-outs today");
        AddLine(lines, all.Where(n => n.Category == "Reminder" && n.Date is DateOnly d && d <= today).ToList(),
            n => $"{n} of your reminders are due");

        if (lines.Count == 0) return null;

        var body = string.Join("\n", lines);
        if (body.Length > MaxBodyLength) body = body[..(MaxBodyLength - 1)].TrimEnd() + "\u2026";
        return new DesktopReminder(PopupTitle, body);
    }

    // One notice: its own sentence. Several: a count, because ten tenants must not give ten sentences.
    private static void AddLine(List<string> lines, List<Notice> group, Func<int, string> many)
    {
        if (group.Count == 0) return;
        lines.Add(group.Count == 1 ? group[0].Title : many(group.Count));
    }

    // "09:00" or nothing sensible: always a valid 24-hour time.
    public static string NormalizeTime(string? text) =>
        TimeOnly.TryParseExact(text ?? "", "HH:mm", System.Globalization.CultureInfo.InvariantCulture,
                               System.Globalization.DateTimeStyles.None, out var t)
            ? t.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)
            : DefaultTime;

    // Puts the two pickers together: "07" and "05" give "07:05". Anything that is not a real time gives the default.
    public static string Compose(string? hour, string? minute) => NormalizeTime($"{hour}:{minute}");

    public const string DefaultTime = "09:00";
}
