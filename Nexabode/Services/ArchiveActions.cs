using Microsoft.EntityFrameworkCore;
using Nexabode.Data;
using Nexabode.Models;

namespace Nexabode.Services;

// Archive and Unarchive for charges, payments and utility bills. Archiving only hides a record from its list; nothing is
// deleted and no total changes. Each method changes the records and writes one change-history entry, saved together,
// and returns how many records really changed (a record that was already in the wanted state is left alone and not counted).
public static class ArchiveActions
{
    public static int Charges(IEnumerable<int> ids, bool archived)
    {
        var wanted = ids.ToList();
        if (wanted.Count == 0) return 0;

        using var db = AppDb.Create();
        var items = new List<ArchivedItem>();
        foreach (var charge in db.Charges.IgnoreQueryFilters()
                     .Include(c => c.Occupancy).ThenInclude(o => o.Tenant)
                     .Where(c => wanted.Contains(c.Id)).ToList())
        {
            if (charge.IsArchived == archived) continue;
            charge.IsArchived = archived;
            items.Add(new ArchivedItem(charge.Id, charge.Occupancy.TenantId, ChargeLabel(charge)));
        }

        AuditService.RecordArchive(db, "Charge", items, archived);
        db.SaveChanges();
        return items.Count;
    }

    public static int Payments(IEnumerable<int> ids, bool archived)
    {
        var wanted = ids.ToList();
        if (wanted.Count == 0) return 0;

        using var db = AppDb.Create();
        var items = new List<ArchivedItem>();
        foreach (var payment in db.Payments.Include(p => p.Tenant).Where(p => wanted.Contains(p.Id)).ToList())
        {
            if (payment.IsArchived == archived) continue;
            payment.IsArchived = archived;
            items.Add(new ArchivedItem(payment.Id, payment.TenantId, PaymentLabel(payment)));
        }

        AuditService.RecordArchive(db, "Payment", items, archived);
        db.SaveChanges();
        return items.Count;
    }

    public static int UtilityBills(IEnumerable<int> ids, bool archived)
    {
        var wanted = ids.ToList();
        if (wanted.Count == 0) return 0;

        using var db = AppDb.Create();
        var items = new List<ArchivedItem>();
        foreach (var bill in db.UtilityBills.Where(b => wanted.Contains(b.Id)).ToList())
        {
            if (bill.IsArchived == archived) continue;
            bill.IsArchived = archived;
            items.Add(new ArchivedItem(bill.Id, null, BillLabel(bill)));
        }

        AuditService.RecordArchive(db, "UtilityBill", items, archived);
        db.SaveChanges();
        return items.Count;
    }

    // "November 2026 rent (Ana Cruz)", "Electricity share (Ana Cruz)"
    internal static string ChargeLabel(Charge c)
    {
        var what = c.ChargeType == ChargeType.Rent
            ? AuditWording.FriendlyMonth(c.BillingMonth) + " rent"
            : (string.IsNullOrWhiteSpace(c.Description) ? c.ChargeType.ToString() : c.Description!.Trim());
        var tenant = c.Occupancy?.Tenant?.FullName;
        return string.IsNullOrWhiteSpace(tenant) ? what : $"{what} ({tenant})";
    }

    // "Receipt RCT-2026-00042, ₱1,500.00 (Ana Cruz)"
    internal static string PaymentLabel(Payment p)
    {
        var receipt = string.IsNullOrWhiteSpace(p.ReceiptNo) ? "Payment" : "Receipt " + p.ReceiptNo;
        var tenant = p.Tenant?.FullName;
        return $"{receipt}, {Fmt.Peso(p.Amount)}" + (string.IsNullOrWhiteSpace(tenant) ? "" : $" ({tenant})");
    }

    // "Electricity, November 2026, ₱3,200.00"
    internal static string BillLabel(UtilityBill b) =>
        $"{b.UtilityType}, {AuditWording.FriendlyMonth(b.BillingMonth)}, {Fmt.Peso(b.TotalAmount)}";
}
