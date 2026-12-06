using System.Globalization;
using System.Text;

namespace Nexabode.Services;

// Turns the change history into a CSV file that opens in Excel. Nothing here touches the database or the screens,
// so it can be tested on its own.
//
// Two layouts: "events" (one row for each action, in plain words, like the timeline) and "records" (one row for each
// stored record, with the raw field names and values, like the technical view).
public static class AuditExport
{
    private const string Newline = "\r\n";

    public static readonly string[] EventHeaders =
        { "When", "By", "Kind", "Tenant", "What happened", "Also changed", "Reason or details", "Saved despite an overlap" };

    public static readonly string[] RecordHeaders =
        { "When", "By", "Tenant", "Record", "Kind", "Field", "Old value", "New value", "Reason", "Saved despite an overlap" };

    public static string When(DateTime when) => when.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    // One CSV cell. Quoted when it has a comma, a quote or a line break. Text that would be read as a formula
    // when the file is opened in Excel ("=...", "+...", "@...") gets a leading apostrophe, because reasons and names
    // in the history are typed by people and the file is meant to be opened and shared.
    public static string Cell(string? value)
    {
        var text = value ?? "";
        if (StartsLikeFormula(text)) text = "'" + text;

        var mustQuote = text.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0;
        return mustQuote ? "\"" + text.Replace("\"", "\"\"") + "\"" : text;
    }

    private static bool StartsLikeFormula(string text)
    {
        if (text.Length == 0) return false;
        var first = text[0];
        if (first is '=' or '+' or '@' or '\t' or '\r') return true;

        // A minus sign is a formula too, unless it is just a negative number ("-50.00", "-.5").
        return first == '-' && text.Length > 1 && !(char.IsDigit(text[1]) || text[1] == '.');
    }

    private static void Line(StringBuilder sb, IEnumerable<string?> cells) =>
        sb.Append(string.Join(",", cells.Select(Cell))).Append(Newline);

    // One row for each action. 'tenantName' turns a tenant id into a name ("" when there is none).
    public static string EventsCsv(IEnumerable<HistoryEvent> events, Func<int?, string> tenantName)
    {
        var sb = new StringBuilder();
        Line(sb, EventHeaders);
        foreach (var e in events)
            Line(sb, new[]
            {
                When(e.When), e.Administrator, e.Category, tenantName(e.TenantId), e.Title,
                string.Join("; ", e.Details), e.Reason, e.IsException ? "Yes" : ""
            });
        return sb.ToString();
    }

    // One row for each stored record, as it was saved.
    public static string RecordsCsv(IEnumerable<AuditItem> records, Func<int?, string> tenantName)
    {
        var sb = new StringBuilder();
        Line(sb, RecordHeaders);
        foreach (var a in records)
            Line(sb, new[]
            {
                When(a.When), a.Administrator, tenantName(a.TenantId), a.EntityType,
                AuditWording.CategoryOf(a.EntityType), a.Field, a.OldValue ?? "", a.NewValue ?? "",
                a.Reason, a.IsException ? "Yes" : ""
            });
        return sb.ToString();
    }

    // "Nexabode-history-2026-12-06.csv", plus the filter when there is one ("-Payment").
    public static string FileName(DateTime today, string? filterLabel = null)
    {
        var tail = new string((filterLabel ?? "").Where(char.IsLetterOrDigit).ToArray());
        return $"Nexabode-history-{today:yyyy-MM-dd}" + (tail.Length == 0 ? "" : "-" + tail) + ".csv";
    }
}
