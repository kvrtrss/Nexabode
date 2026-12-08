using Microsoft.EntityFrameworkCore;
using Nexabode.Data;
using Nexabode.Models;

namespace Nexabode.Services;

// A tenant who already has a share on another bill that covers the same utility, days and room.
public sealed record DoubleBilling(int TenantId, string TenantName, UtilityBill OtherBill);

// Finds utility bills that would charge the same tenant twice for the same utility on the same days.
// A whole-house bill covers every room, so it clashes with any room bill (and the other way round).
public static class UtilityOverlap
{
    // Whole house (null) covers every room; two room bills clash only when they are for the same room.
    public static bool ScopesOverlap(int? roomA, int? roomB) => roomA == null || roomB == null || roomA == roomB;

    public static bool SameUtility(string a, string b) =>
        string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    // True when two bills of the same utility cover some of the same days and some of the same rooms.
    public static bool Conflicts(string typeA, int? roomA, BillPeriod periodA,
                                 string typeB, int? roomB, BillPeriod periodB) =>
        SameUtility(typeA, typeB) && ScopesOverlap(roomA, roomB) && UtilityRules.PeriodsOverlap(periodA, periodB);

    // The saved, not-voided bills that clash with a bill of this utility, room and period.
    // 'ignoreBillId' leaves out the bill being checked itself.
    public static List<UtilityBill> ConflictingBills(AppDbContext db, string type, int? roomId,
                                                     BillPeriod period, int? ignoreBillId)
    {
        var lower = type.Trim().ToLower();
        return db.UtilityBills.Include(b => b.Room)
            .Where(b => !b.IsVoided && b.Id != (ignoreBillId ?? -1) && b.UtilityType.ToLower() == lower)
            .ToList()
            .Where(b => ScopesOverlap(roomId, b.RoomId)
                        && UtilityRecalculation.PeriodOf(b) is BillPeriod p && UtilityRules.PeriodsOverlap(p, period))
            .ToList();
    }

    // Tenants (by id) who already hold an active share of a clashing bill.
    public static List<DoubleBilling> DoubleBilled(AppDbContext db, UtilityBill bill, BillPeriod period,
                                                   IReadOnlyCollection<int> tenantIds)
    {
        var others = ConflictingBills(db, bill.UtilityType, bill.RoomId, period, bill.Id);
        if (others.Count == 0 || tenantIds.Count == 0) return new();

        var otherIds = others.Select(b => b.Id).ToList();
        var shares = db.Charges   // voided shares are filtered out by the model
            .Include(c => c.Occupancy).ThenInclude(o => o.Tenant)
            .Where(c => c.UtilityBillId != null && otherIds.Contains(c.UtilityBillId.Value) && c.AdjustsChargeId == null)
            .ToList();

        return shares
            .Where(c => tenantIds.Contains(c.Occupancy.TenantId))
            .Select(c => new DoubleBilling(c.Occupancy.TenantId, c.Occupancy.Tenant.FullName,
                                           others.First(b => b.Id == c.UtilityBillId)))
            .DistinctBy(d => (d.TenantId, d.OtherBill.Id))
            .OrderBy(d => d.TenantName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    // ---------- Wording ----------

    public static string ScopeText(UtilityBill b) => b.RoomId == null ? "Whole house" : b.Room?.RoomName ?? "One room";

    // "- Whole house, 2026-12: Dec 1, 2026 to Dec 31, 2026"
    public static string BillLine(UtilityBill b) =>
        UtilityRecalculation.PeriodOf(b) is BillPeriod p
            ? $"- {ScopeText(b)}, {b.BillingMonth}: {Fmt.Date(p.Start)} to {Fmt.Date(p.End)}"
            : $"- {ScopeText(b)}, {b.BillingMonth}";

    // Asked when adding a bill that clashes with others.
    public static string AddWarning(string type, string scope, IEnumerable<UtilityBill> others) =>
        $"Another bill for {type} already covers some of the same days and rooms as this {scope} bill:\n\n" +
        string.Join("\n", others.Select(BillLine)) +
        "\n\nA whole-house bill includes every room, so tenants could be charged for the same days twice. " +
        "Add this bill anyway?";

    // Asked when splitting a bill would charge a tenant who already has a share on a clashing bill.
    public static string SplitWarning(string type, IReadOnlyList<DoubleBilling> hits)
    {
        var names = hits.Select(h => h.TenantName).Distinct().ToList();
        var who = names.Count <= 5 ? ClashWarnings.JoinNames(names) : Fmt.Count(names.Count, "tenant");
        var bills = string.Join("\n", hits.Select(h => h.OtherBill).DistinctBy(b => b.Id).Select(BillLine));
        return $"{who} already {(names.Count == 1 ? "has" : "have")} a share of another {type} bill for the same days:\n\n{bills}\n\n" +
               "Splitting this bill would charge them for the same days a second time. Split it anyway?";
    }

    // Asked before restoring a voided bill whose shares would charge a tenant a second time.
    public static string RestoreWarning(string type, IReadOnlyList<DoubleBilling> hits)
    {
        var names = hits.Select(h => h.TenantName).Distinct().ToList();
        var who = names.Count <= 5 ? ClashWarnings.JoinNames(names) : Fmt.Count(names.Count, "tenant");
        var bills = string.Join("\n", hits.Select(h => h.OtherBill).DistinctBy(b => b.Id).Select(BillLine));
        return $"{who} already {(names.Count == 1 ? "has" : "have")} a share of another {type} bill for the same days:\n\n{bills}\n\n" +
               "Restoring this bill would charge them for the same days a second time. Restore it anyway?";
    }
}
