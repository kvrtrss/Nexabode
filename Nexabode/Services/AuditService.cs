using Nexabode.Data;
using Nexabode.Models;

namespace Nexabode.Services;

public static class AuditService
{
    // Adds the entry to the same context as the change itself, so both are saved together
    // by the caller's SaveChanges (the correction and its record succeed or fail as one).
    public static void Record(AppDbContext db, string entityType, int entityId, int? tenantId,
                              string field, string? oldValue, string? newValue,
                              string reason, bool conflictException = false, string? administrator = null)
    {
        db.AuditLog.Add(new AuditLogEntry
        {
            ChangedAt = Clock.Now,
            Administrator = administrator ?? Session.Administrator,
            EntityType = entityType,
            EntityId = entityId,
            TenantId = tenantId,
            Field = field,
            OldValue = oldValue,
            NewValue = newValue,
            Reason = reason,
            IsConflictException = conflictException
        });
    }

    // For something that has already happened and has no database change of its own to save it with (a sign-in, a
    // sign-out, a backup restore, an export). A failure to write the entry is swallowed on purpose: the action itself
    // worked, and it must never look like it failed because its history line could not be written.
    public static void RecordQuietly(string entityType, string field, string? oldValue, string? newValue,
                                     string reason, string? administrator = null, int entityId = 0, int? tenantId = null)
    {
        try
        {
            using var db = AppDb.Create();
            Record(db, entityType, entityId, tenantId, field, oldValue, newValue, reason, administrator: administrator);
            db.SaveChanges();
        }
        catch (Exception)
        {
            // not critical
        }
    }

    // Hiding records from a list (or showing them again) is one action, so it is one history record: the record's
    // name when it was one, or "12 charges" when it was many. The caller saves, together with the change itself.
    public static void RecordArchive(AppDbContext db, string entityType, IReadOnlyList<ArchivedItem> items, bool archived)
    {
        if (items.Count == 0) return;

        var one = items.Count == 1 ? items[0] : null;
        AuditService.Record(db, entityType, one?.Id ?? 0, one?.TenantId,
            archived ? AuditWording.ArchivedField : AuditWording.UnarchivedField,
            null, AuditWording.ArchiveSummary(entityType, items.Select(i => i.Label).ToList()),
            archived ? "Hidden from the list. Totals, reports and statements are not affected."
                     : "Shown in the list again.");
    }
}

// One record that was archived or unarchived: its id, whose it is (when it belongs to a tenant), and its name.
public sealed record ArchivedItem(int Id, int? TenantId, string Label);