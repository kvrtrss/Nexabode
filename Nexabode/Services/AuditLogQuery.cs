using Microsoft.EntityFrameworkCore;
using Nexabode.Data;
using Nexabode.Models;

namespace Nexabode.Services;

// Reads the change history for the history window: newest first, narrowed by person and by date.
// The narrowing is done by the database, so a long history does not have to be loaded to look at one week.
public static class AuditLogQuery
{
    // How many records the window loads at most. When there are more, the window says so and asks for a narrower date range.
    public const int Limit = 5000;

    public sealed class Page
    {
        public List<AuditLogEntry> Entries { get; init; } = new();
        public bool HasMore { get; init; }   // true when older records matched but were left out
    }

    // 'person' is the name of whoever made the change ("" or null = everyone). 'fromDay' and 'toDay' are whole days and
    // both include their own day.
    public static Page Load(AppDbContext db, int? tenantId = null, string? person = null,
                            DateOnly? fromDay = null, DateOnly? toDay = null, int limit = Limit)
    {
        var query = db.AuditLog.AsNoTracking().AsQueryable();

        if (tenantId != null) query = query.Where(a => a.TenantId == tenantId);
        if (!string.IsNullOrWhiteSpace(person)) query = query.Where(a => a.Administrator == person);
        if (fromDay != null)
        {
            var start = fromDay.Value.ToDateTime(TimeOnly.MinValue);
            query = query.Where(a => a.ChangedAt >= start);
        }
        if (toDay != null)
        {
            var end = toDay.Value.AddDays(1).ToDateTime(TimeOnly.MinValue);   // before the start of the next day
            query = query.Where(a => a.ChangedAt < end);
        }

        var rows = query.OrderByDescending(a => a.Id).Take(limit + 1).ToList();
        return new Page { Entries = rows.Take(limit).ToList(), HasMore = rows.Count > limit };
    }

    // Everyone who has made a change, for the Person drop-down (it is not narrowed by the other filters).
    public static List<string> People(AppDbContext db, int? tenantId = null)
    {
        var query = db.AuditLog.AsNoTracking().AsQueryable();
        if (tenantId != null) query = query.Where(a => a.TenantId == tenantId);
        return query.Select(a => a.Administrator).Distinct().ToList()
                    .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}
