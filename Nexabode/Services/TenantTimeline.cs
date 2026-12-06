using Microsoft.EntityFrameworkCore;
using Nexabode.Data;
using Nexabode.Models;

namespace Nexabode.Services;

// One line of a timeline: something that happened to a tenant, or one step in the life of a charge.
// It is only what the screen needs to draw a card; nothing here is stored.
public sealed class TimelineItem
{
    public DateOnly Date { get; init; }
    public DateTime? At { get; init; }          // the exact time, for changes taken from the change history
    public int Order { get; init; }             // for the same day: stay, charge, payment, then changes
    public string Category { get; init; } = ""; // Stay, Billing or Payment: only picks the color of the card
    public string Title { get; init; } = "";
    public string Subtitle { get; init; } = "";
    public string Amount { get; init; } = "";
    public string Status { get; init; } = "";   // Paid, Partial, Overdue, Voided ... shown as a small label
    public bool Muted { get; init; }            // voided, cancelled or not happened yet: shown softer
    public string DateText { get; init; } = ""; // replaces the date when the exact day is not known ("December 2026")
    public List<string> Lines { get; init; } = new();

    public string WhenText => DateText != "" ? DateText : Fmt.Date(Date);
}

// The life of one charge, in order: stay, bill, charge, payments and receipts, changes, and how it ended.
public sealed record ChargeFlow(int ChargeId, int TenantId, string Tenant, string Title, string Status,
                                string Amount, List<TimelineItem> Steps);

// Builds the "what happened" views of a tenant and of a charge. Everything is read from records that already
// exist (stays, charges, payments, receipts, the change history), so it needs no database change and nothing
// can fall out of step with the real records.
public static class TenantTimeline
{
    private const int OrderStay = 0;
    private const int OrderCharge = 1;
    private const int OrderPayment = 2;
    private const int OrderChange = 3;
    private const int OrderResult = 9;

    // ---------- Everything that happened to one tenant ----------

    // Newest first, like the change history.
    public static List<TimelineItem> ForTenant(AppDbContext db, int tenantId, DateOnly today)
    {
        var items = new List<TimelineItem>();

        var stays = db.Occupancies.IgnoreQueryFilters()
            .Include(o => o.Bed).ThenInclude(b => b.Room)
            .Where(o => o.TenantId == tenantId)
            .ToList();
        AddStays(items, stays, today);

        var charges = ChargeQuery(db).Where(c => c.Occupancy.TenantId == tenantId).ToList();
        var titles = charges.ToDictionary(c => c.Id, ChargeTitle);

        var payments = db.Payments.IgnoreQueryFilters()
            .Include(p => p.Allocations)
            .Where(p => p.TenantId == tenantId)
            .ToList();

        var audit = db.AuditLog.Where(a => a.TenantId == tenantId).OrderByDescending(a => a.Id).ToList();
        var prints = PrintsOf(audit);

        foreach (var c in charges) items.Add(ChargeItem(c, today));
        foreach (var p in payments) items.Add(PaymentItem(p, titles, prints));
        items.AddRange(Changes(audit));

        return Newest(items);
    }

    // ---------- The life of one charge ----------

    // Oldest first, so it reads from the start to the end. Null when the charge no longer exists.
    public static ChargeFlow? ForCharge(AppDbContext db, int chargeId, DateOnly today)
    {
        var c = ChargeQuery(db)
            .Include(x => x.Occupancy).ThenInclude(o => o.Tenant)
            .Include(x => x.Occupancy).ThenInclude(o => o.Bed).ThenInclude(b => b.Room)
            .FirstOrDefault(x => x.Id == chargeId);
        if (c == null) return null;

        var tenantId = c.Occupancy.TenantId;
        var steps = new List<TimelineItem>();

        // 1. The stay the charge belongs to.
        steps.Add(new TimelineItem
        {
            Date = c.Occupancy.MoveInDate, Order = OrderStay, Category = "Stay",
            Title = $"Stay: {BedText(c.Occupancy)}",
            Subtitle = $"Since {Fmt.Date(c.Occupancy.MoveInDate)}",
            Amount = Fmt.Peso(c.Occupancy.AgreedRent) + " / month"
        });

        // 2. Where the charge came from.
        var bill = c.UtilityBill;
        if (bill != null)
        {
            var shares = db.Charges.IgnoreQueryFilters()
                .Where(x => x.UtilityBillId == bill.Id && !x.IsVoided)
                .Select(x => x.Occupancy.TenantId)
                .Distinct()
                .Count();
            var scope = bill.RoomId == null ? "whole house" : "one room";
            steps.Add(new TimelineItem
            {
                Date = c.DueDate, Order = OrderCharge, Category = "Billing",
                DateText = BillingHelpers.MonthLabel(bill.BillingMonth),
                Title = $"{bill.UtilityType} bill added",
                Subtitle = $"{BillingHelpers.MonthLabel(bill.BillingMonth)}, {scope}",
                Amount = Fmt.Peso(bill.TotalAmount),
                Muted = bill.IsVoided,
                Status = bill.IsVoided ? "Voided" : "",
                Lines = new List<string> { $"Split between {Fmt.Count(shares, "tenant")}" }
            });
        }

        // 3. The charge itself.
        var lines = new List<string>();
        AddDescription(c, lines);
        steps.Add(new TimelineItem
        {
            Date = c.DueDate, Order = OrderCharge, Category = "Billing",
            DateText = c.ChargeType == ChargeType.Rent ? BillingHelpers.MonthLabel(c.BillingMonth) : "",
            Title = c.ChargeType == ChargeType.Rent ? $"Rent generated for {BillingHelpers.MonthLabel(c.BillingMonth)}"
                  : bill != null ? $"{BillingHelpers.ItemOf(c)} share charged to the tenant"
                  : ChargeTitle(c),
            Subtitle = $"Due {Fmt.Date(c.DueDate)}",
            Amount = Fmt.Peso(c.Amount),
            Lines = lines
        });

        // 4. What happened to it afterwards, by date.
        var events = new List<TimelineItem>();

        var payments = Applied(c).ToList();
        var audit = db.AuditLog.Where(a => a.TenantId == tenantId).OrderByDescending(a => a.Id).ToList();
        var prints = PrintsOf(audit);

        foreach (var a in payments)
        {
            var p = a.Payment;
            var more = new List<string>();
            if (p.Amount > a.AmountApplied)
                more.Add($"The payment was {Fmt.Peso(p.Amount)}; the rest went to other charges");
            AddPrintLine(more, p.Id, prints);
            events.Add(new TimelineItem
            {
                Date = p.PaymentDate, Order = OrderPayment, Category = "Payment",
                Title = p.Source == DepositService.PaymentSource ? "Paid from deposit" : "Payment received",
                Subtitle = PaymentDetail(p),
                Amount = Fmt.Peso(a.AmountApplied),
                Lines = more
            });
        }

        var related = audit.Where(a =>
            (a.EntityType == "Charge" && a.EntityId == c.Id) ||
            (bill != null && a.EntityType == "UtilityBill" && a.EntityId == bill.Id &&
             a.Field.Contains("share", StringComparison.OrdinalIgnoreCase)))
            .Where(a => !CoveredByRecords(a.EntityType, a.Field))
            .ToList();
        events.AddRange(Changes(related));

        if (c.RefundedAmount > 0)
            events.Add(new TimelineItem
            {
                Date = c.RefundedOn ?? c.DueDate, Order = OrderPayment, Category = "Payment",
                Title = "Money given back to the tenant", Amount = Fmt.Peso(c.RefundedAmount)
            });

        steps.AddRange(Oldest(events));

        // 5. How it stands now.
        var paid = PaidOf(c);
        var status = BillingRules.ChargeStatus(c.Amount, paid, c.DueDate, today, c.IsVoided, c.RefundedAmount);
        var resultLines = new List<string>();
        string resultTitle;
        DateOnly resultDate;
        if (c.IsVoided)
        {
            resultTitle = "Voided";
            resultDate = c.VoidedOn ?? c.DueDate;
            if (!string.IsNullOrWhiteSpace(c.VoidReason)) resultLines.Add("Reason: " + c.VoidReason!.Trim());
        }
        else if (c.Amount - paid <= 0)
        {
            resultTitle = "Settled";
            resultDate = SettledOn(c) ?? c.DueDate;
        }
        else
        {
            resultTitle = status == "Overdue" ? "Overdue" : "Still open";
            resultDate = c.DueDate;
            resultLines.Add($"Balance {Fmt.Peso(c.Amount - paid)}");
        }
        steps.Add(new TimelineItem
        {
            Date = resultDate, Order = OrderResult, Category = "Billing",
            Title = resultTitle,
            Status = status,
            Muted = c.IsVoided,
            Lines = resultLines
        });

        return new ChargeFlow(c.Id, tenantId, c.Occupancy.Tenant.FullName, ChargeTitle(c), status,
                              Fmt.Peso(c.Amount), steps);
    }

    // ---------- Pieces ----------

    // Charges with what the timeline needs. Voided charges and cancelled stays are included: they are part of what
    // happened, so the usual filters are switched off here.
    private static IQueryable<Charge> ChargeQuery(AppDbContext db) =>
        db.Charges.IgnoreQueryFilters()
            .Include(c => c.UtilityBill)
            .Include(c => c.Allocations).ThenInclude(a => a.Payment)
            .Include(c => c.Occupancy);

    private static string BedText(Occupancy o) => $"{o.Bed.Room.RoomName} / {o.Bed.BedLabel}";

    // "December 2026 rent", "Electricity share, December 2026", or the description of any other charge.
    public static string ChargeTitle(Charge c) => c.ChargeType switch
    {
        ChargeType.Rent => $"{BillingHelpers.MonthLabel(c.BillingMonth)} rent",
        ChargeType.Utility => $"{BillingHelpers.ItemOf(c)} share, {BillingHelpers.MonthLabel(c.BillingMonth)}",
        _ => string.IsNullOrWhiteSpace(c.Description) ? "Other charge" : c.Description!.Trim()
    };

    // Payments that count: the ones of a voided payment are removed when it is voided, this only makes sure.
    private static IEnumerable<PaymentAllocation> Applied(Charge c) =>
        c.Allocations.Where(a => !a.Payment.IsVoided).OrderBy(a => a.Payment.PaymentDate).ThenBy(a => a.PaymentId);

    private static decimal PaidOf(Charge c) => Applied(c).Sum(a => a.AmountApplied);

    // The day the payment that made the charge whole was received.
    private static DateOnly? SettledOn(Charge c)
    {
        var total = 0m;
        foreach (var a in Applied(c))
        {
            total += a.AmountApplied;
            if (total >= c.Amount) return a.Payment.PaymentDate;
        }
        return null;
    }

    private static void AddDescription(Charge c, List<string> lines)
    {
        // "Monthly rent" says nothing new; "Rent (12 of 31 days)" does.
        if (c.ChargeType == ChargeType.Rent && !string.IsNullOrWhiteSpace(c.Description) &&
            !c.Description!.Trim().Equals("Monthly rent", StringComparison.OrdinalIgnoreCase))
            lines.Add(c.Description.Trim());
    }

    private static string PaymentDetail(Payment p)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(p.ReceiptNo)) parts.Add("Receipt " + p.ReceiptNo!.Trim());
        if (p.Source != DepositService.PaymentSource && !string.IsNullOrWhiteSpace(p.Method)) parts.Add(p.Method!.Trim());
        if (!string.IsNullOrWhiteSpace(p.ReferenceNo)) parts.Add("Ref " + p.ReferenceNo!.Trim());
        return string.Join(" · ", parts);
    }

    private static void AddStays(List<TimelineItem> items, IEnumerable<Occupancy> stays, DateOnly today)
    {
        foreach (var s in stays)
        {
            var bed = BedText(s);

            if (s.IsCancelled)
            {
                var why = new List<string>();
                if (!string.IsNullOrWhiteSpace(s.CancelReason)) why.Add("Reason: " + s.CancelReason!.Trim());
                items.Add(new TimelineItem
                {
                    Date = s.CancelledOn ?? s.MoveInDate, Order = OrderStay, Category = "Stay",
                    Title = $"Stay cancelled: {bed}",
                    Subtitle = $"It was from {Fmt.Date(s.MoveInDate)}. Kept for the records.",
                    Status = "Cancelled", Muted = true, Lines = why
                });
                continue;
            }

            var lines = new List<string> { $"Rent {Fmt.Peso(s.AgreedRent)} a month" };
            if (s.Deposit > 0) lines.Add($"Deposit {Fmt.Peso(s.Deposit)}");
            items.Add(new TimelineItem
            {
                Date = s.MoveInDate, Order = OrderStay, Category = "Stay",
                Title = $"Moved in: {bed}", Lines = lines
            });

            if (s.MovedOutOn is DateOnly left)
            {
                items.Add(new TimelineItem
                {
                    Date = left, Order = OrderStay, Category = "Stay", Title = $"Moved out: {bed}"
                });
            }
            else if (s.MoveOutDate is DateOnly last)
            {
                var future = last > today;
                items.Add(new TimelineItem
                {
                    Date = last, Order = OrderStay, Category = "Stay",
                    Title = $"Last day: {bed}",
                    Subtitle = future ? "Planned" : "Move-out not confirmed yet",
                    Muted = future
                });
            }
        }
    }

    private static TimelineItem ChargeItem(Charge c, DateOnly today)
    {
        var paid = PaidOf(c);
        var status = BillingRules.ChargeStatus(c.Amount, paid, c.DueDate, today, c.IsVoided, c.RefundedAmount);

        var lines = new List<string>();
        AddDescription(c, lines);
        foreach (var a in Applied(c))
        {
            var line = $"Paid {Fmt.Peso(a.AmountApplied)} on {Fmt.Date(a.Payment.PaymentDate)}";
            if (!string.IsNullOrWhiteSpace(a.Payment.ReceiptNo)) line += " · Receipt " + a.Payment.ReceiptNo!.Trim();
            lines.Add(line);
        }

        if (c.IsVoided)
        {
            lines.Add("Voided" + (c.VoidedOn is DateOnly v ? " on " + Fmt.Date(v) : "") +
                      (string.IsNullOrWhiteSpace(c.VoidReason) ? "" : ": " + c.VoidReason!.Trim()));
        }
        else if (c.Amount - paid <= 0)
        {
            if (SettledOn(c) is DateOnly settled && c.Amount > 0) lines.Add("Settled on " + Fmt.Date(settled));
        }
        else
        {
            lines.Add($"Balance {Fmt.Peso(c.Amount - paid)}");
        }

        if (c.RefundedAmount > 0)
            lines.Add($"{Fmt.Peso(c.RefundedAmount)} given back" + (c.RefundedOn is DateOnly r ? " on " + Fmt.Date(r) : ""));

        return new TimelineItem
        {
            Date = c.DueDate, Order = OrderCharge, Category = "Billing",
            Title = ChargeTitle(c),
            Subtitle = $"Due {Fmt.Date(c.DueDate)}",
            Amount = Fmt.Peso(c.Amount),
            Status = status,
            Muted = c.IsVoided,
            Lines = lines
        };
    }

    private static TimelineItem PaymentItem(Payment p, Dictionary<int, string> chargeTitles,
                                            Dictionary<int, (int Count, DateTime Last)> prints)
    {
        var lines = new List<string>();
        foreach (var a in p.Allocations.OrderBy(a => a.ChargeId))
            lines.Add($"Applied to {(chargeTitles.TryGetValue(a.ChargeId, out var t) ? t : "a charge")}: {Fmt.Peso(a.AmountApplied)}");

        if (p.IsVoided)
            lines.Add("Voided" + (p.VoidedOn is DateOnly v ? " on " + Fmt.Date(v) : "") +
                      (string.IsNullOrWhiteSpace(p.VoidReason) ? "" : ": " + p.VoidReason!.Trim()));
        if (!string.IsNullOrWhiteSpace(p.Remarks)) lines.Add("Note: " + p.Remarks!.Trim());
        AddPrintLine(lines, p.Id, prints);

        return new TimelineItem
        {
            Date = p.PaymentDate, Order = OrderPayment, Category = "Payment",
            Title = p.Source == DepositService.PaymentSource ? "Paid from deposit" : "Payment received",
            Subtitle = PaymentDetail(p),
            Amount = Fmt.Peso(p.Amount),
            Status = p.IsVoided ? "Voided" : "",
            Muted = p.IsVoided,
            Lines = lines
        };
    }

    // ---------- Receipts printed, and changes from the history ----------

    private const string ReceiptPrinted = "Receipt printed";

    // How often each payment's receipt was printed, and when last. The history already records every print.
    private static Dictionary<int, (int Count, DateTime Last)> PrintsOf(IEnumerable<AuditLogEntry> audit) =>
        audit.Where(a => a.EntityType == "Payment" && a.Field == ReceiptPrinted)
             .GroupBy(a => a.EntityId)
             .ToDictionary(g => g.Key, g => (g.Count(), g.Max(a => a.ChangedAt)));

    private static void AddPrintLine(List<string> lines, int paymentId, Dictionary<int, (int Count, DateTime Last)> prints)
    {
        if (!prints.TryGetValue(paymentId, out var p)) return;
        var last = Fmt.Date(DateOnly.FromDateTime(p.Last));
        lines.Add(p.Count == 1 ? $"Receipt printed on {last}" : $"Receipt printed {p.Count} times, last on {last}");
    }

    // Records the timeline already shows from the real records, so they are not listed a second time as changes.
    public static bool CoveredByRecords(string entityType, string field) =>
        (entityType == "Payment" && (field == "Recorded" || field == ReceiptPrinted)) ||
        (entityType == "Stay" && (field == "Created" || field == "MovedOut")) ||
        (entityType == "UtilityBill" && field.EndsWith(": share added", StringComparison.OrdinalIgnoreCase));

    // The change history of the tenant, in the same words as Change history, one card for each action.
    private static List<TimelineItem> Changes(IEnumerable<AuditLogEntry> entries)
    {
        var newestFirst = entries
            .Where(a => !CoveredByRecords(a.EntityType, a.Field))
            .OrderByDescending(a => a.Id)
            .Select(a => new AuditItem(a.Id, a.ChangedAt, a.Administrator, a.EntityType, a.Field, a.OldValue,
                                       a.NewValue, a.Reason, a.IsConflictException, a.TenantId, a.EntityId));

        return AuditWording.Group(newestFirst).Select(e =>
        {
            var lines = new List<string>(e.Details) { e.ReasonLabel + ": " + e.Reason };
            if (e.IsException) lines.Add("Saved although it overlaps another stay.");
            return new TimelineItem
            {
                Date = DateOnly.FromDateTime(e.When), At = e.When, Order = OrderChange,
                Category = e.Category, Title = e.Title,
                Subtitle = $"{AuditWording.TimeText(e.When)} by {e.Administrator}",
                Lines = lines
            };
        }).ToList();
    }

    // ---------- Order ----------

    public static List<TimelineItem> Newest(IEnumerable<TimelineItem> items) =>
        items.OrderByDescending(i => i.Date).ThenByDescending(i => i.Order)
             .ThenByDescending(i => i.At ?? DateTime.MinValue).ToList();

    public static List<TimelineItem> Oldest(IEnumerable<TimelineItem> items) =>
        items.OrderBy(i => i.Date).ThenBy(i => i.Order)
             .ThenBy(i => i.At ?? DateTime.MinValue).ToList();
}
