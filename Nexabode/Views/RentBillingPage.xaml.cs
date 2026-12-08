using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.EntityFrameworkCore;
using Nexabode.Data;
using Nexabode.Models;
using Nexabode.Services;

namespace Nexabode.Views;

public partial class RentBillingPage : Page
{
    public class RentRow
    {
        public int OccupancyId { get; set; }
        public string Tenant { get; set; } = "";
        public string Bed { get; set; } = "";
        public string Details { get; set; } = "";
        public decimal Amount { get; set; }
        public decimal Paid { get; set; }
        public bool Generated { get; set; }
        public bool IsVoided { get; set; }
        public DateOnly? DueDate { get; set; }
        public decimal Balance => Amount - Paid;
        // For rent that exists: the rent charge together with the adjustment charges added to it. Amount and Paid above
        // are the totals of both, so the page shows what the tenant really owes for the month.
        public RentTotal? Totals { get; set; }
        // The rent charge on its own (what Edit rent changes). The same as Amount and Paid when there is no adjustment.
        public decimal BaseAmount => Totals?.Rent.Amount ?? Amount;
        public decimal BasePaid => Totals?.Rent.Paid ?? Paid;
        public bool HasAdjustments => Totals?.HasAdjustments ?? false;
        public int? ChargeId { get; set; }
        public bool IsArchived { get; set; }
        // True when full rent was wanted but this tenant has more than one stay in the month, so it was billed by days.
        public bool ByDaysBecauseOfSeveralStays { get; set; }
        public bool Settled => Generated && (IsVoided || Balance <= 0);
        // Payment status for rent that exists (Paid, Partial, Unpaid or Overdue), the same words as Billing Charges.
        public string Status => IsVoided ? "Voided"
                              : IsArchived && Settled ? "Archived"
                              : Generated ? BillingRules.ChargeStatus(Amount, Paid, Totals?.StatusDueDate ?? DueDate ?? DateOnly.MaxValue,
                                                                      DateOnly.FromDateTime(DateTime.Today))
                              : "Not generated";
        public string DueText => DueDate is DateOnly due ? Fmt.Date(due) : "";
        public string BalanceText => Generated && !IsVoided ? Fmt.Peso(Math.Max(0, Balance)) : "";
        // Two-line rows: second line of the first column (bed and details), and of the rent column (what is left).
        public string LineTwo => string.Join("  ·  ", new[] { Bed, Details, Totals?.Note }.Where(t => !string.IsNullOrWhiteSpace(t)));
        public string BalanceLine => Generated && !IsVoided ? (Balance <= 0 ? "Paid in full" : $"Balance {Fmt.Peso(Balance)}") : "";
    }

    private List<RentRow> _rows = new();
    private bool _ready;
    private string _emptyMessage = "";   // the page's own "no rent to show" text, put back when the search is cleared

    public RentBillingPage()
    {
        InitializeComponent();
        _emptyMessage = EmptyText.Text;

        // Right-click on a row offers the same actions as the buttons.
        GridMenu.Attach(RentGrid, TimelineButton, EditRentButton, RestoreRentButton, VoidRentButton, ArchiveButton, UnarchiveButton);
        Loaded += (_, _) => Setup();
    }

    // ---------- Helpers ----------


    private Window? Owner => Window.GetWindow(this);

    private static bool TryDate(string text, out DateOnly date) =>
        DateOnly.TryParse(text.Trim(), CultureInfo.CurrentCulture, DateTimeStyles.None, out date);

    private static bool TryMoney(string text, out decimal value) =>
        decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out value);

    private DateOnly? SelectedMonth => MonthPick.SelectedMonth;

    private void Setup()
    {
        _ready = true;
        MonthPick.Initialize(BillingHelpers.CurrentMonthStart());   // loads the list through MonthPick_Changed
    }

    private void MonthPick_Changed(object? sender, EventArgs e)
    {
        if (!_ready || SelectedMonth is null) return;
        LoadList();
    }

    // The usual due date for a month, from the house setting in Settings.
    private static DateOnly UsualDue(DateOnly monthStart) =>
        RentDueRules.UsualDueDate(monthStart, AppSettings.Load().RentDueDay);

    // Opens the little menu with the less common actions.
    private void More_Click(object sender, RoutedEventArgs e)
    {
        if (MoreButton.ContextMenu is not { } menu) return;
        menu.PlacementTarget = MoreButton;
        menu.IsOpen = true;
    }

    // "Charge timeline": the whole life of the selected rent charge, from the stay to how it ended.
    private void ChargeTimeline_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedRow is { ChargeId: int chargeId }) TenantTimelineWindow.ShowForCharge(Window.GetWindow(this), chargeId);
    }

    private void ShowArchived_Changed(object sender, RoutedEventArgs e)
    {
        if (_ready) LoadList();
    }

    private void Archive_Click(object sender, RoutedEventArgs e) => SetArchived(true);

    private void Unarchive_Click(object sender, RoutedEventArgs e) => SetArchived(false);

    private void SetArchived(bool archived)
    {
        var ids = SelectedRows
            .Where(r => r.ChargeId != null && r.IsArchived != archived && (!archived || r.Settled))
            .Select(r => r.ChargeId!.Value)
            .ToList();
        ArchiveCharges(ids, archived);
    }

    private void ArchiveSettled_Click(object sender, RoutedEventArgs e)
    {
        var ids = _rows
            .Where(r => r.ChargeId != null && !r.IsArchived && !r.IsVoided && r.Settled)
            .Select(r => r.ChargeId!.Value)
            .ToList();
        if (ids.Count == 0)
        {
            Say.Info("There are no fully paid rent charges to archive for this month.");
            return;
        }

        var month = MonthPick.DisplayText;
        var answer = ConfirmActionDialog.YesNo(
            $"Archive {Fmt.Count(ids.Count, "fully paid rent charge")} for {month}?\n\n" +
            "They are only hidden from this list. Totals, reports and statements are not affected, " +
            "and the rent still counts as generated. You can show the charges again with Show archived and Unarchive.",
            "Archive settled rent", confirmText: "Archive");
        if (answer != MessageBoxResult.Yes) return;

        ArchiveCharges(ids, true);
    }

    private void ArchiveCharges(List<int> ids, bool archived)
    {
        if (ids.Count == 0) return;

        ArchiveActions.Charges(ids, archived);   // saves the change and its history entry together

        LoadList();
    }

    private void ShowVoided_Changed(object sender, RoutedEventArgs e)
    {
        if (_ready) LoadList();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_ready) LoadList();
    }

    private void RentGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private RentRow? SelectedRow =>
        RentGrid.SelectedItems.Count == 1 ? RentGrid.SelectedItem as RentRow : null;

    private List<RentRow> SelectedRows =>
        RentGrid.SelectedItems.OfType<RentRow>().ToList();

    private void UpdateButtons()
    {
        TimelineButton.IsEnabled = SelectedRow is { Generated: true, ChargeId: not null };
        EditRentButton.IsEnabled = SelectedRow is { Generated: true, IsVoided: false, ChargeId: not null };
        RestoreRentButton.IsEnabled = SelectedRow is { Generated: true, IsVoided: true, ChargeId: not null };
        VoidRentButton.IsEnabled = SelectedRow is { Generated: true, IsVoided: false, ChargeId: not null };

        var rows = SelectedRows;
        ArchiveButton.IsEnabled = rows.Any(r => r.ChargeId != null && !r.IsArchived && r.Settled);
        UnarchiveButton.IsEnabled = rows.Any(r => r.IsArchived);
    }

    // ---------- The list: what rent exists and what is still to be generated ----------

    private static List<RentRow> BuildRows(AppDbContext db, DateOnly start, bool fullRentForPartial, DateOnly usualDue)
    {
        var end = start.AddMonths(1).AddDays(-1);
        var key = BillingHelpers.MonthKey(start);

        var stays = db.Occupancies
            .Include(o => o.Tenant)
            .Include(o => o.Bed).ThenInclude(b => b.Room)
            .Where(o => o.MoveInDate <= end && (o.MoveOutDate == null || o.MoveOutDate >= start))
            .ToList();

        // A tenant with more than one stay in the month (for example, a bed change) is billed
        // by days for each stay, so they never pay the full rent twice.
        var multiStayTenants = stays
            .GroupBy(s => s.TenantId)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToHashSet();

        // Voided rent charges are included on purpose: they count as already billed.
        var existing = db.Charges.IgnoreQueryFilters()
            .Include(c => c.Allocations)
            .Where(c => c.BillingMonth == key && c.ChargeType == ChargeType.Rent)
            .ToList()
            .GroupBy(c => c.OccupancyId)
            .ToDictionary(g => g.Key, g => g.First());

        // Adjustment charges (rent raised after the month's rent was paid) belong to the rent they adjust, so the row
        // shows the rent and its adjustments added together.
        var adjustments = RentTotals.AdjustmentsFor(db, existing.Values.Select(c => c.Id));

        var rows = new List<RentRow>();

        foreach (var stay in stays.OrderBy(s => s.Tenant.FullName).ThenBy(s => s.MoveInDate))
        {
            var bed = $"{stay.Bed.Room.RoomName} / {stay.Bed.BedLabel}";

            if (existing.TryGetValue(stay.Id, out var charge))
            {
                // A voided rent charge is shown on its own: it no longer counts, and neither do its adjustments.
                var totals = RentTotals.Of(charge, charge.IsVoided ? null : adjustments.GetValueOrDefault(charge.Id));
                rows.Add(new RentRow
                {
                    OccupancyId = stay.Id,
                    Tenant = stay.Tenant.FullName,
                    Bed = bed,
                    Details = charge.Description ?? "Monthly rent",
                    Amount = totals.Amount,
                    Paid = totals.Paid,
                    Totals = totals,
                    Generated = true,
                    IsVoided = charge.IsVoided,
                    ChargeId = charge.Id,
                    IsArchived = charge.IsArchived,
                    DueDate = charge.DueDate
                });
                continue;
            }

            // Rent that has not been generated yet is only expected for a month that has not come when the stay itself
            // says so: it has a planned move-out date, or it starts in that month (a reservation). A stay with no end
            // date is not carried into the future, so the months ahead do not fill up with "Not generated" rows for
            // tenants who are simply still staying. Generated rent above is always shown, in any month.
            if (start > BillingHelpers.CurrentMonthStart() && stay.MoveOutDate == null && stay.MoveInDate < start)
                continue;

            // Partial months are charged the full rent unless the user chose to bill by days. A tenant with more
            // than one stay in the month is always billed by days, so they never pay full rent twice.
            var byDays = !fullRentForPartial || multiStayTenants.Contains(stay.TenantId);
            var handover = stay.MoveOutDate is DateOnly outDay &&
                stays.Any(s => s.TenantId == stay.TenantId && s.Id != stay.Id && s.MoveInDate == outDay);

            var rent = BillingRules.CalculateRent(stay.AgreedRent, stay.MoveInDate, stay.MoveOutDate,
                                                  start, byDays, handover);
            if (rent == null) continue;   // no billable days this month

            rows.Add(new RentRow
            {
                OccupancyId = stay.Id,
                Tenant = stay.Tenant.FullName,
                Bed = bed,
                Details = rent.Description,
                Amount = rent.Amount,
                // Never due before the stay starts, so a new tenant is not overdue on their first day.
                DueDate = RentDueRules.DueDate(usualDue, stay.MoveInDate),
                ByDaysBecauseOfSeveralStays = fullRentForPartial && rent.IsPartial && multiStayTenants.Contains(stay.TenantId)
            });
        }

        return rows;
    }

    private void LoadList()
    {
        if (SelectedMonth is not DateOnly start) return;

        var today = DateOnly.FromDateTime(DateTime.Today);

        using var db = AppDb.Create();
        var settings = AppSettings.Load();
        _rows = BuildRows(db, start, settings.FullRentForPartialMonths, UsualDue(start));
        DueInfoText.Text = $"Rent is due on day {Math.Clamp(settings.RentDueDay, 1, 31)} of each month, " +
                           "or on the move-in day for a tenant who moves in later. Change the usual day in Settings." +
                           (start > BillingHelpers.CurrentMonthStart()
                               ? " This month has not come yet, so only tenants with a move-out date, or who move in this month, are listed."
                               : "");
        var showVoided = ShowVoidedCheck.IsChecked == true;
        var showArchived = ShowArchivedCheck.IsChecked == true;
        var query = SearchBox.Text.Trim();
        RentGrid.ItemsSource = _rows
            .Where(r => showVoided || !r.IsVoided)
            .Where(r => showArchived || !(r.IsArchived && r.Settled))
            .Where(r => query.Length == 0
                || r.Tenant.Contains(query, StringComparison.OrdinalIgnoreCase)
                || r.Bed.Contains(query, StringComparison.OrdinalIgnoreCase)
                || r.Details.Contains(query, StringComparison.OrdinalIgnoreCase)
                || r.Status.Contains(query, StringComparison.OrdinalIgnoreCase))
            .ToList();
        EmptyText.Text = query.Length > 0 && _rows.Count > 0 && RentGrid.Items.Count == 0
            ? "No rent charges match your search. Clear the search box to see them all."
            : _emptyMessage;
        EmptyText.Visibility = RentGrid.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var live = _rows.Where(r => !r.IsVoided).ToList();
        var generated = live.Where(r => r.Generated).ToList();
        var missing = live.Count - generated.Count;
        var unpaid = generated.Sum(r => Math.Max(0, r.Balance));
        // Overdue is judged part by part: an adjustment added today is not late just because the rent was due earlier.
        var overdue = generated.Sum(r => r.Totals is { } t
            ? t.OverdueBalance(today)
            : (r.DueDate is DateOnly due && due < today ? Math.Max(0, r.Balance) : 0m));

        TotalCard.Value = Fmt.Peso(live.Sum(r => r.Amount));
        TotalCard.Caption = "Expected this month";
        TotalCard.Tone = "Neutral";

        GeneratedCard.Value = generated.Count.ToString();
        // When every row is voided, say so: otherwise the page looks as if nobody stayed this month.
        var voidedCount = _rows.Count(r => r.IsVoided);
        GeneratedCard.Caption = live.Count == 0 && voidedCount > 0
                                    ? (showVoided ? $"{voidedCount} voided: select one to restore it"
                                                  : $"{voidedCount} voided: tick Show voided to see them")
                              : live.Count == 0 ? "No stays this month"
                              : missing == 0 ? "All rent generated"
                              : $"{missing} not generated yet";
        GeneratedCard.Tone = live.Count == 0 ? "Neutral" : missing > 0 ? "Warning" : "Success";

        UnpaidCard.Value = Fmt.Peso(unpaid);
        UnpaidCard.Caption = "Outstanding rent";
        UnpaidCard.Tone = unpaid > 0 ? "Warning" : "Success";

        OverdueCard.Value = Fmt.Peso(overdue);
        OverdueCard.Caption = overdue > 0 ? "Past due date" : "Nothing overdue";
        OverdueCard.Tone = overdue > 0 ? "Danger" : "Success";

        // The main button says how much is left to do, and switches off when there is nothing to generate.
        PageHeaderControl.ActionText = missing > 0 ? $"Generate rent ({missing})" : "Generate rent";
        PageHeaderControl.ActionEnabled = missing > 0;

        UpdateButtons();
    }

    // ---------- Void and restore a rent charge ----------

    // A charge is never deleted, only voided (the record is kept and it can be restored). These use the same windows as
    // Billing Charges (see ChargeActionsUi), so a charge is handled the same way on both pages.
    // Voiding rent is final on purpose (a free month, a charge made in error): a voided charge is not created again by
    // Generate rent. Restore brings the same charge back, updated to what the stay would be billed now.
    private void RestoreRent_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedRow is not RentRow { Generated: true, IsVoided: true, ChargeId: int chargeId }) return;
        if (ChargeActionsUi.Restore(Owner, chargeId)) LoadList();
    }

    private void VoidRent_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedRow is not RentRow { Generated: true, IsVoided: false, ChargeId: int chargeId }) return;
        if (ChargeActionsUi.Void(Owner, chargeId)) LoadList();
    }

    // ---------- Edit a generated rent charge ----------

    private void EditRent_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedRow is not RentRow { Generated: true, IsVoided: false, ChargeId: int chargeId } row) return;

        // The amount is locked once money has been paid on the charge, the same rule as Billing Charges. It is also locked
        // when adjustment charges have been added to it: the row shows the total of both, and the adjustments belong to
        // the rent as it was billed.
        var canEditAmount = row.BasePaid == 0 && !row.HasAdjustments;

        var fields = new List<(string Label, string Value)>
        {
            ("Details", row.Details),
            ("Due date",
                (row.DueDate ?? DateOnly.FromDateTime(DateTime.Today)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
        };
        if (canEditAmount)
            fields.Add(("Amount", row.BaseAmount.ToString("0.##", CultureInfo.CurrentCulture)));
        fields.Add(("Reason for the change", ""));
        var reasonIndex = fields.Count - 1;

        var note = canEditAmount
            ? $"Rent: {Fmt.Peso(row.BaseAmount)}. Only this charge is changed. If you later edit the tenant's stay, " +
              "Nexabode compares this charge with the rent calculated for the new dates and may suggest an adjustment."
            : row.HasAdjustments
                ? $"Rent charge: {Fmt.Peso(row.BaseAmount)}, plus {Fmt.Peso(row.Totals!.AdjustmentTotal)} in adjustments added after it was billed " +
                  $"(total {Fmt.Peso(row.Amount)}). The amount cannot be changed here. To correct an adjustment, edit or void it on Billing Charges."
                : $"Rent: {Fmt.Peso(row.BaseAmount)}. The amount cannot be changed because a payment has been applied to this charge. " +
                  "If the amount is wrong, void the payment first.";

        var isDate = fields.Select(f => f.Label == "Due date").ToArray();   // the due date is picked from a calendar

        var v = FormDialog.Ask(Owner, $"Edit rent: {row.Tenant}", "Save changes", fields.ToArray(),
            vals =>
            {
                if (vals[0].Trim() == "") return "Enter the details of the charge.";
                if (!TryDate(vals[1], out _)) return "Select the due date.";
                if (canEditAmount && (!TryMoney(vals[2], out var amount) || MoneyRounding.Round(amount) <= 0))
                    return "Enter the amount as a number greater than zero.";
                if (!ReasonRules.IsReal(vals[reasonIndex])) return "Enter a reason for the change (at least 3 letters or digits).";
                return null;
            }, note, dates: isDate);
        if (v == null) return;

        // A short review of what changes. If nothing did, there is nothing to save.
        {
            TryDate(v[1], out var reviewDue);
            var reviewFields = new List<(string Field, string? Old, string? New)>
            {
                ("Details", row.Details, v[0]),
                ("Due date", row.DueDate is DateOnly oldDue ? Fmt.Date(oldDue) : "(empty)", Fmt.Date(reviewDue))
            };
            if (canEditAmount)
            {
                TryMoney(v[2], out var reviewAmount);
                reviewFields.Add(("Amount", Fmt.Peso(row.BaseAmount), Fmt.Peso(MoneyRounding.Round(reviewAmount))));
            }
            var reviewList = ConfirmWording.Changes(reviewFields.ToArray());
            if (reviewList.Count == 0) return;
            if (!ConfirmActionDialog.Ask(Owner, "Edit rent",
                    ConfirmWording.EditRecord($"{row.Tenant}'s rent", reviewList), "Save changes")) return;
        }

        // Rent control (RA 9653): raising the amount asks first. Only asks; what was acknowledged goes into the reason.
        var rentControlNote = "";
        if (canEditAmount && TryMoney(v[2], out var askedAmount) &&
            !RentControlUi.AskForCharge(Owner, chargeId, row.BaseAmount, MoneyRounding.Round(askedAmount), out rentControlNote)) return;

        using var db = AppDb.Create();
        var charge = db.Charges
            .Include(c => c.Allocations)
            .Include(c => c.Occupancy)
            .FirstOrDefault(c => c.Id == chargeId);

        if (charge == null)
        {
            Say.Info("This rent charge has been voided, so it cannot be edited.");
            LoadList();
            return;
        }
        if (canEditAmount && charge.Allocations.Count > 0)
        {
            Say.Info("A payment was just applied to this charge, so the amount cannot be changed. Nothing was saved.");
            LoadList();
            return;
        }
        if (canEditAmount && ChargeActions.HasActiveAdjustments(db, charge))
        {
            Say.Info("An adjustment was just added to this rent, so the amount cannot be changed here. Nothing was saved.");
            LoadList();
            return;
        }

        var reason = v[reasonIndex].Trim();
        if (rentControlNote != "") reason += " " + rentControlNote;
        var key = charge.BillingMonth;
        var tenantId = charge.Occupancy.TenantId;
        var changes = 0;

        void Change(string field, string? oldValue, string? newValue)
        {
            if (oldValue == newValue) return;
            AuditService.Record(db, "Charge", charge.Id, tenantId, $"Rent {key}: {field}", oldValue, newValue, reason);
            changes++;
        }

        var newDetails = v[0].Trim();
        if (newDetails != (charge.Description ?? "Monthly rent"))
        {
            Change("description", charge.Description, newDetails);
            charge.Description = newDetails;
        }

        TryDate(v[1], out var newDue);
        Change("due date", StayEditService.DateText(charge.DueDate), StayEditService.DateText(newDue));
        charge.DueDate = newDue;

        if (canEditAmount)
        {
            TryMoney(v[2], out var typed);
            var newAmount = MoneyRounding.Round(typed);
            Change("amount", StayEditService.MoneyText(charge.Amount), StayEditService.MoneyText(newAmount));
            charge.Amount = newAmount;
        }

        if (changes == 0)
        {
            Say.Info("No changes were made.");
            return;
        }

        db.SaveChanges();   // the edit and its history entries are saved together or not at all
        LoadList();
    }

    // ---------- Generate ----------

    // The page's main button. If a row that is Not generated is selected, the window opens with that tenant chosen;
    // otherwise nobody is chosen and the person picks who to generate rent for.
    private void GenerateAll_Click(object sender, RoutedEventArgs e) =>
        OpenGenerateWindow(SelectedRow is { Generated: false, IsVoided: false } row ? row.OccupancyId : null);

    private void OpenGenerateWindow(int? occupancyId)
    {
        if (SelectedMonth is not DateOnly start)
        {
            Say.Info("Select a billing month first.");
            return;
        }

        if (!_rows.Any(r => !r.Generated && !r.IsVoided))
        {
            Say.Info(_rows.Count == 0
                ? "No tenants stayed during this month, so there is no rent to generate."
                : "All rent for this month has already been generated.");
            return;
        }

        var settings = AppSettings.Load();
        var monthName = MonthPick.DisplayText ?? "this month";

        // Worked out inside the window for both ways of charging, and again whenever the due date changes.
        List<RentRow> Build(bool fullRent, DateOnly usualDue)
        {
            using var db = AppDb.Create();
            return BuildRows(db, start, fullRent, usualDue).Where(r => !r.Generated && !r.IsVoided).ToList();
        }

        var choice = GenerateRentDialog.Ask(Owner, monthName, UsualDue(start), settings.FullRentForPartialMonths, Build, occupancyId);
        if (choice == null) return;

        // The partial-month option is remembered for the whole property, as before.
        AppSettings.Update(s => s.FullRentForPartialMonths = choice.FullRent);
        Generate(choice.Rows, start, choice.UsualDue);
    }

    // The window itself was the confirmation, so this goes straight to saving.
    private void Generate(List<RentRow> todo, DateOnly start, DateOnly due)
    {
        var count = todo.Count;
        var partial = todo.Count(r => r.Details.StartsWith("Rent (", StringComparison.Ordinal));
        var key = BillingHelpers.MonthKey(start);

        using (var db = AppDb.Create())
        {
            foreach (var row in todo)
            {
                db.Charges.Add(new Charge
                {
                    OccupancyId = row.OccupancyId,
                    BillingMonth = key,
                    ChargeType = ChargeType.Rent,
                    Description = row.Details,
                    Amount = row.Amount,
                    DueDate = row.DueDate ?? due
                });
            }

            // One history entry for the whole run (not one per tenant), saved together with the charges.
            AuditService.Record(db, "Charge", 0, null, $"Rent {key}: generated", null,
                $"{count} charges, {StayEditService.MoneyText(todo.Sum(r => r.Amount))}", "Rent generated");

            try
            {
                db.SaveChanges();   // all new charges are saved together or not at all
            }
            catch (DbUpdateException)
            {
                Say.Info("The rent charges could not be saved and nothing was saved. Some of them may already exist for this month.\n\n" +
                     "The list has been refreshed. Check it and try again.");
                LoadList();
                return;
            }
        }

        LoadList();

        var message = $"Rent charges created: {count}.";
        if (partial > 0)
            message += $"\n\n{Fmt.Count(partial, "charge")} {(partial == 1 ? "was" : "were")} calculated by days (a move-in or move-out during the month, or more than one stay this month).";
        Say.Info(message);
    }
}