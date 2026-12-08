using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Microsoft.EntityFrameworkCore;
using Nexabode.Data;
using Nexabode.Models;
using Nexabode.Services;
using System.Globalization;

namespace Nexabode.Views;

public partial class TenantsPage : Page
{
    public class StayInfo
    {
        public int Id { get; set; }
        public string Bed { get; set; } = "";
        public DateOnly MoveIn { get; set; }
        public DateOnly? MoveOut { get; set; }
        public DateOnly? LastDay { get; set; }   // the last day the stay holds its bed (earlier than MoveOut when the tenant was moved out early)
        public decimal Rent { get; set; }
        public decimal Deposit { get; set; }
        public decimal DepositRefunded { get; set; }
        public DateOnly? DepositRefundedOn { get; set; }
        public List<string> SharedWith { get; set; } = new();   // other tenants booked on this bed on some of the same days
    }

    // A stay that was removed after it had been billed. Shown greyed in Stay history, nothing more.
    public class CancelledStayInfo
    {
        public string Bed { get; set; } = "";
        public DateOnly MoveIn { get; set; }
        public DateOnly? MoveOut { get; set; }
        public string Line { get; set; } = "";
    }

    public class TenantRow
    {
        public int Id { get; set; }
        public string FullName { get; set; } = "";
        public bool HasClash { get; set; }   // a stay of this tenant clashes with another stay
        public string NameText => HasClash ? "\u26A0 " + FullName : FullName;
        public string? Gender { get; set; }
        public string GenderText => Gender ?? "-";
        public string? Contact { get; set; }
        public string? EmergencyContact { get; set; }
        public string? SchoolOrWork { get; set; }
        public string? Notes { get; set; }
        public string CurrentBed { get; set; } = "-";
        public string MoveInText { get; set; } = "-";
        public string Status { get; set; } = "";
        public decimal Balance { get; set; }
        public decimal Overdue { get; set; }
        public DepositSummary Deposit { get; set; } = new(0, 0, 0);   // deposit paid, refunded, and used for charges
        public int? OccupancyId { get; set; }
        public DateOnly? ActiveMoveIn { get; set; }
        public DateOnly? LeavingOn { get; set; }   // the last day, when a move-out date is already set
        public List<StayInfo> Stays { get; set; } = new();
        public List<CancelledStayInfo> Cancelled { get; set; } = new();

        // True when the tenant had a stay on any day of the month starting on 'monthStart'.
        // A tenant with no stay at all has no dates to place them in a month, so they are always listed.
        public bool StayedIn(DateOnly monthStart)
        {
            if (Stays.Count == 0) return true;
            var monthEnd = monthStart.AddMonths(1).AddDays(-1);
            return Stays.Any(s => s.MoveIn <= monthEnd && (s.LastDay == null || s.LastDay >= monthStart));
        }

        // Two-line rows in the list. Second line of the first column: gender and contact; on a narrow list the bed and contact.
        public string LineTwo => JoinParts(Gender, Contact, "No contact details");
        public string LineTwoCompact => JoinParts(CurrentBed == "-" ? null : CurrentBed, Contact, "No bed");
        public string BedText => CurrentBed == "-" ? "No bed" : CurrentBed;
        public string BedLineTwo => ActiveMoveIn is DateOnly movedIn
            ? $"Moved in {Fmt.Date(movedIn)}" + (LeavingOn is DateOnly leaving ? $"  ·  leaving {Fmt.Date(leaving)}" : "")
            : "";

        private static string JoinParts(string? a, string? b, string none)
        {
            var parts = new[] { a, b }.Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
            return parts.Count == 0 ? none : string.Join("  ·  ", parts);
        }
    }

    private List<TenantRow> _all = new();
    private int? _selectedId;
    private bool _ready;
    private bool _binding;

    public TenantsPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            MonthPick.Initialize(BillingHelpers.CurrentMonthStart());   // the list opens on the current month
            _ready = true;
            Reload();
        };
    }

    // ---------- Helpers ----------


    // Windows opened from the details window belong to it, so they appear above it.
    private Window? Owner => (Window?)_details ?? Window.GetWindow(this);

    private static Brush Res(string key) => (Brush)Application.Current.FindResource(key);

    private static string? Blank(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static bool TryMoney(string text, out decimal value) =>
    decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out value) && value >= 0;

    private TenantRow? Current => TenantGrid.SelectedItem as TenantRow;

    private static string? NameError(string name, int exceptId)
    {
        var clean = name.Trim();
        if (clean == "") return "Enter the tenant's full name.";

        var lower = clean.ToLower();
        using var db = AppDb.Create();
        return db.Tenants.Any(t => t.FullName.ToLower() == lower && t.Id != exceptId)
            ? "A tenant with this name already exists. If they are a different person, add a detail to tell them apart (for example \"Juan Cruz Jr.\")."
            : null;
    }

    // A warning (not a block) when another tenant already has this contact number. Asked inside the form, so the
    // window stays open with everything typed if the administrator wants to correct the number. Null = carry on.
    // 'ignoreIfSameAs' is the tenant's own saved number when editing: an unchanged number is not asked about again.
    private static string? ContactWarning(string contact, int exceptId, string? ignoreIfSameAs)
    {
        var clean = (contact ?? "").Trim();
        if (clean == "" || clean == (ignoreIfSameAs ?? "").Trim()) return null;

        List<string> others;
        using (var db = AppDb.Create())
            others = DuplicateContacts.Find(db, clean, exceptId);
        if (others.Count == 0) return null;

        return ConfirmActionDialog.Ask(null, "Contact number already used",
                   DuplicateContacts.Warning(clean, others), "Save anyway", "Go back")
            ? null
            : DuplicateContacts.NotAccepted;
    }

    // ---------- Loading ----------

    private void Reload(int? select = null)
    {
        if (select != null) _selectedId = select;

        var today = DateOnly.FromDateTime(DateTime.Today);

        using var db = AppDb.Create();

        var tenants = db.Tenants.OrderBy(t => t.FullName).ToList();

        var stays = db.Occupancies
            .Include(o => o.Bed).ThenInclude(b => b.Room)
            .ToList()
            .GroupBy(o => o.TenantId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(o => o.MoveInDate).ToList());

        // Cancelled stays are hidden from every query on purpose. They are read here only to be listed in Stay history.
        var cancelledStays = db.Occupancies.IgnoreQueryFilters()
            .Where(o => o.IsCancelled)
            .Include(o => o.Bed).ThenInclude(b => b.Room)
            .ToList()
            .GroupBy(o => o.TenantId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(o => o.MoveInDate).ToList());

        var charges = db.Charges
            .Include(c => c.Allocations)
            .Include(c => c.Occupancy)
            .ToList()
            .GroupBy(c => c.Occupancy.TenantId)
            .ToDictionary(g => g.Key, g => g.ToList());

        // Deposit already used to pay charges, per tenant. A voided payment is not counted, so its money is back in the deposit.
        var depositUsed = db.Payments
            .Where(p => !p.IsVoided && p.Source == DepositService.PaymentSource)
            .ToList()
            .GroupBy(p => p.TenantId)
            .ToDictionary(g => g.Key, g => g.Sum(p => p.Amount));

        // Stays that still hold their bed (not ended, not moved out), for spotting two tenants on one bed.
        // This is the same set the Rooms & Beds page checks.
        var tenantNames = tenants.ToDictionary(t => t.Id, t => t.FullName);
        var holding = stays.Values
            .SelectMany(s => s)
            .Where(o => (o.MoveOutDate == null || o.MoveOutDate >= today) && o.MovedOutOn == null)
            .ToList();

        _all = tenants.Select(t =>
        {
            stays.TryGetValue(t.Id, out var list);
            list ??= new();
            charges.TryGetValue(t.Id, out var tenantCharges);
            tenantCharges ??= new();
            depositUsed.TryGetValue(t.Id, out var used);

            // A stay is current through its move-out date, unless the administrator already confirmed the tenant left.
            var currentStays = list
                .Where(o => (o.MoveOutDate == null || o.MoveOutDate >= today) && o.MovedOutOn == null)
                .OrderBy(o => o.MoveInDate)
                .ToList();
            var active = currentStays.FirstOrDefault();
            // Staying until the move-out date, "Moving out" on that day, "Moved out" from the day after
            // (or at once, when the administrator presses Move out).
            var status = active != null
                ? (active.MoveInDate > today ? "Reserved" : active.MoveOutDate == today ? "Moving out" : "Staying")
                : list.Count > 0 ? "Moved out" : "No stay yet";

            var balance = tenantCharges.Sum(c => c.Amount - c.Allocations.Sum(a => a.AmountApplied));
            var overdue = tenantCharges
                .Where(c => c.DueDate < today)
                .Sum(c => Math.Max(0, c.Amount - c.Allocations.Sum(a => a.AmountApplied)));

            static string BedName(Occupancy o) => $"{o.Bed.Room.RoomName} / {o.Bed.BedLabel}";

            // Other tenants booked on the same bed on some of the same days as this stay.
            List<string> SharedWith(Occupancy o) => (o.MoveOutDate == null || o.MoveOutDate >= today) && o.MovedOutOn == null
                ? holding
                    .Where(x => x.TenantId != o.TenantId && x.BedId == o.BedId &&
                                StayRules.Overlap(o.BedRange(), x.BedRange()) != null)
                    .Select(x => tenantNames[x.TenantId])
                    .Distinct().OrderBy(n => n).ToList()
                : new List<string>();

            var ownOverlap = list.Any(a => list.Any(b => a.Id < b.Id &&
                StayRules.Overlaps(new StayRange(a.Id, a.MoveInDate, a.MoveOutDate), new StayRange(b.Id, b.MoveInDate, b.MoveOutDate))));

            var stayInfos = list.Select(o => new StayInfo
            {
                Id = o.Id,
                Bed = BedName(o),
                MoveIn = o.MoveInDate,
                MoveOut = o.MoveOutDate,
                LastDay = StayRules.LastDayHoldingBed(o.MoveOutDate, o.MovedOutOn),
                Rent = o.AgreedRent,
                Deposit = o.Deposit,
                DepositRefunded = o.DepositRefunded,
                DepositRefundedOn = o.DepositRefundedOn,
                SharedWith = SharedWith(o)
            }).ToList();

            return new TenantRow
            {
                Id = t.Id,
                FullName = t.FullName,
                HasClash = ownOverlap || stayInfos.Any(s => s.SharedWith.Count > 0),
                Gender = GenderRules.Normalize(t.Gender),
                Contact = t.Contact,
                EmergencyContact = t.EmergencyContact,
                SchoolOrWork = t.SchoolOrWork,
                Notes = t.Notes,
                Status = status,
                Balance = balance,
                Overdue = overdue,
                Deposit = new DepositSummary(list.Sum(o => o.Deposit), list.Sum(o => o.DepositRefunded), used),
                CurrentBed = active != null
                    ? BedName(active)
                      + (active.MoveOutDate is DateOnly until ? $" (until {Fmt.Date(until)})" : "")
                      + (currentStays.Count > 1 ? $"  +{Fmt.Count(currentStays.Count - 1, "more stay", "more stays")}" : "")
                    : "-",
                MoveInText = active != null ? Fmt.Date(active.MoveInDate) : "-",
                OccupancyId = active?.Id,
                ActiveMoveIn = active?.MoveInDate,
                LeavingOn = status == "Moving out" ? active!.MoveOutDate : null,
                Stays = stayInfos,
                Cancelled = cancelledStays.TryGetValue(t.Id, out var cancelledList)
                    ? cancelledList.Select(o => new CancelledStayInfo
                    {
                        Bed = BedName(o),
                        MoveIn = o.MoveInDate,
                        MoveOut = o.MoveOutDate,
                        Line = StayCancelRules.HistoryLine(o.CancelledOn, o.CancelReason)
                    }).ToList()
                    : new List<CancelledStayInfo>()
            };
        }).ToList();

        UpdateStats();
        ApplyFilter();
    }

    private void UpdateStats()
    {
        var owing = _all.Count(r => r.Balance > 0);
        var overdue = _all.Sum(r => r.Overdue);

        TotalCard.Value = _all.Count.ToString();
        TotalCard.Caption = _all.Count == 0 ? "Add your first tenant" : _all.Count == 1 ? "tenant record" : "tenant records";
        TotalCard.Tone = "Info";

        StayingCard.Value = _all.Count(r => r.Status is "Staying" or "Moving out").ToString();
        StayingCard.Caption = "currently in a bed";
        StayingCard.Tone = _all.Any(r => r.Status is "Staying" or "Moving out") ? "Success" : "Neutral";

        ReservedCard.Value = _all.Count(r => r.Status == "Reserved").ToString();
        ReservedCard.Caption = "moving in soon";
        ReservedCard.Tone = "Warning";

        BalanceCard.Value = Fmt.Peso(_all.Sum(r => r.Balance));
        BalanceCard.Caption = owing == 0 ? "Everyone is settled" : $"{owing} {(owing == 1 ? "tenant owes" : "tenants owe")} money";
        BalanceCard.Tone = overdue > 0 ? "Danger" : owing > 0 ? "Warning" : "Success";
    }

    private void ApplyFilter()
    {
        var filter = (FilterCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "All tenants";
        var query = SearchBox.Text.Trim();
        var queryKey = PhoneRules.SearchKey(query);
        var showArchived = ShowArchivedCheck.IsChecked == true;
        var month = MonthPick.SelectedMonth;

        var rows = _all
            .Where(r => month is not DateOnly m || r.StayedIn(m))   // only tenants who stayed in the chosen month
            .Where(r => filter != "All tenants"      // a specific filter always shows what it names
                     || showArchived
                     || query != ""                  // searching looks through everyone
                     || r.Id == _selectedId          // keep the tenant you are working on in view
                     || !IsArchived(r))
            .Where(r => filter switch
            {
                "Staying" => r.Status is "Staying" or "Moving out",
                "Moving out" => r.Status == "Moving out",
                "Reserved" => r.Status == "Reserved",
                "Moved out" => r.Status == "Moved out",
                "No stay yet" => r.Status == "No stay yet",
                "Has balance" => r.Balance > 0,
                _ => true
            })
            .Where(r => query == ""
                || r.FullName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || (r.Contact ?? "").Contains(query, StringComparison.OrdinalIgnoreCase)
                || (queryKey.Length >= 3 && PhoneRules.SearchKey(r.Contact).Contains(queryKey))   // 09175550102 finds both 0917 555 0102 and +63 917 555 0102
                || r.CurrentBed.Contains(query, StringComparison.OrdinalIgnoreCase))
            .ToList();

        _binding = true;   // ignore selection events while the list is being rebuilt
        TenantGrid.ItemsSource = rows;
        TenantGrid.SelectedItem = rows.FirstOrDefault(r => r.Id == _selectedId);
        _binding = false;

        ShowDetail();
    }

    private void FilterCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_ready) ApplyFilter();
    }

    private void MonthPick_Changed(object? sender, EventArgs e)
    {
        if (_ready) ApplyFilter();
    }

    // A moved-out tenant with nothing owed and no deposit left is "archived": hidden from the default list, never deleted.
    private static bool IsArchived(TenantRow r) => r.Status == "Moved out" && r.Balance <= 0 && r.Deposit.Held <= 0;

    private void ShowArchived_Changed(object sender, RoutedEventArgs e)
    {
        if (_ready) ApplyFilter();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_ready) ApplyFilter();
    }

    private void TenantGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_binding) return;
        _selectedId = Current?.Id;
        ShowDetail();
    }

    // ---------- Details panel ----------

    // ---------- Selected tenant: toolbar and details window ----------

    private TenantDetailsWindow? _details;

    internal int? CurrentId => Current?.Id;

    internal TenantRow? RowFor(int id) => _all.FirstOrDefault(r => r.Id == id);

    // The buttons above the list that apply to the selected tenant. Everything else is in the details window.
    private void ShowDetail()
    {
        var t = Current;
        ViewButton.IsEnabled = t != null;
        EditTenantButton.IsEnabled = t != null;
        MoveInToolbarButton.IsEnabled = t is { Status: "Moved out" or "No stay yet" };
        MoveOutToolbarButton.IsEnabled = t is { Status: "Staying" or "Moving out" or "Reserved" };
        MoveOutToolbarButton.Content = t?.Status == "Reserved" ? "Cancel reservation" : "Move out";

        _details?.Refresh();   // keeps an open details window up to date after every action
    }

    // Everything this tenant owes and has paid, in one window. Opened from the details window (there is no button for it
    // on the Tenants page toolbar any more).
    internal void ViewAccount_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { } t) return;

        var window = new TenantAccountWindow(t.Id);
        if (Owner != null) window.Owner = Owner;
        window.ShowDialog();
        Reload(t.Id);   // a payment may have been recorded in the window
    }

    private void ViewDetails_Click(object sender, RoutedEventArgs e) => OpenDetails();

    // Opens the details window for the selected tenant. Windows opened from inside it belong to it.
    private void OpenDetails()
    {
        if (Current is not { } t || _details != null) return;

        var window = new TenantDetailsWindow(this, t.Id);
        if (Owner != null) window.Owner = Owner;
        _details = window;
        try { window.ShowDialog(); }
        finally { _details = null; }
    }

    private void TenantGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        // Only a double-click on a row (not on the header or the empty area) opens the details.
        for (var element = e.OriginalSource as DependencyObject; element != null; element = VisualTreeHelper.GetParent(element))
        {
            if (element is DataGridRow) { OpenDetails(); return; }
            if (element is DataGrid) return;
        }
    }

    // A narrow table (small screen) drops the Bed column and puts the bed under the name instead.
    private void TenantGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged) return;
        var compact = TenantGrid.ActualWidth < 560;
        if ((TenantGrid.Tag as string == "Compact") == compact) return;

        TenantGrid.Tag = compact ? "Compact" : null;
        BedColumn.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        GridColumnFix.Refresh(TenantGrid);
    }

    // ---------- Actions ----------

    private void AddTenant_Click(object sender, RoutedEventArgs e)
    {
        // Same window as Edit tenant, so both look and behave the same.
        var v = TenantDialog.Ask(Owner, "Add tenant", "Add tenant", null, new TenantValues(),
            vals => NameError(vals.FullName, 0) ?? GenderRules.Error(vals.Gender)
                    ?? ContactWarning(vals.Contact, 0, null));
        if (v == null) return;

        using var db = AppDb.Create();
        var tenant = new Tenant
        {
            FullName = v.FullName.Trim(),
            Gender = GenderRules.Normalize(v.Gender),
            Contact = Blank(v.Contact),
            EmergencyContact = Blank(v.EmergencyContact),
            SchoolOrWork = Blank(v.SchoolOrWork),
            Notes = Blank(v.Notes)
        };
        db.Tenants.Add(tenant);
        db.SaveChanges();
        AuditService.Record(db, "Tenant", tenant.Id, tenant.Id, "Added", null, tenant.FullName, "New tenant");
        db.SaveChanges();

        FilterCombo.SelectedIndex = 0;   // make sure the new tenant isn't hidden by a filter
        SearchBox.Text = "";
        Reload(tenant.Id);
    }

    internal void EditTenant_Click(object sender, RoutedEventArgs e)
    {
        var t = Current;
        if (t == null) return;

        var current = new TenantValues
        {
            FullName = t.FullName,
            Gender = GenderRules.Display(t.Gender),
            Contact = t.Contact ?? "",
            EmergencyContact = t.EmergencyContact ?? "",
            SchoolOrWork = t.SchoolOrWork ?? "",
            Notes = t.Notes ?? ""
        };

        // What is about to change. If nothing did, the window stays open and says so (like Edit stay).
        List<string> ChangesFor(TenantValues x) => ConfirmWording.Changes(
            ("Full name", t.FullName, x.FullName),
            ("Gender", GenderRules.Display(t.Gender), GenderRules.Display(x.Gender)),
            ("Contact number", t.Contact, x.Contact),
            ("Emergency contact", t.EmergencyContact, x.EmergencyContact),
            ("School or work", t.SchoolOrWork, x.SchoolOrWork),
            ("Notes", t.Notes, x.Notes));

        var v = TenantDialog.Ask(Owner, "Edit tenant", "Save changes", t.FullName, current,
            vals => NameError(vals.FullName, t.Id) ?? GenderRules.Error(vals.Gender)
                    ?? (ChangesFor(vals).Count == 0 ? "Nothing was changed. Select Cancel to close this window." : null)
                    ?? ContactWarning(vals.Contact, t.Id, t.Contact));
        if (v == null) return;

        // A short review of what changes, like Edit charge. Back leaves the tenant as they were.
        var changes = ChangesFor(v);
        if (changes.Count == 0) return;
        if (!ConfirmActionDialog.Ask(Owner, "Edit tenant", ConfirmWording.EditTenant(t.FullName, changes), "Save changes"))
            return;

        using var db = AppDb.Create();
        var entity = db.Tenants.Find(t.Id)!;

        // One history entry for each detail that changed, saved together with the change itself.
        void Log(string field, string? before, string? after)
        {
            if ((before ?? "") == (after ?? "")) return;
            AuditService.Record(db, "Tenant", t.Id, t.Id, field, before, after, "Tenant details edited");
        }
        Log("Full name", entity.FullName, v.FullName.Trim());
        Log("Gender", GenderRules.Display(entity.Gender), GenderRules.Display(v.Gender));
        Log("Contact number", entity.Contact, Blank(v.Contact));
        Log("Emergency contact", entity.EmergencyContact, Blank(v.EmergencyContact));
        Log("School or work", entity.SchoolOrWork, Blank(v.SchoolOrWork));
        Log("Notes", entity.Notes, Blank(v.Notes));

        entity.FullName = v.FullName.Trim();
        entity.Gender = GenderRules.Normalize(v.Gender);
        entity.Contact = Blank(v.Contact);
        entity.EmergencyContact = Blank(v.EmergencyContact);
        entity.SchoolOrWork = Blank(v.SchoolOrWork);
        entity.Notes = Blank(v.Notes);
        db.SaveChanges();

        Reload(t.Id);
    }

    internal void EditStay_Click(object sender, RoutedEventArgs e)
    {
        var t = Current;
        if (t == null || t.Stays.Count == 0) return;

        // The stay the tenant is in now (the one Move out acts on), otherwise their most recent one.
        var id = t.OccupancyId ?? t.Stays.OrderByDescending(s => s.MoveIn).First().Id;
        EditStay(id);
    }

    internal void EditStay(int occupancyId)
    {
        var t = Current;
        if (t == null || t.Stays.All(s => s.Id != occupancyId)) return;

        StayActions.Edit(Owner, occupancyId, () => Reload(t.Id));
    }

    internal void RefundDeposit_Click(object sender, RoutedEventArgs e)
    {
        var t = Current;
        if (t == null) return;

        DepositSummary summary;
        using (var db = AppDb.Create())
            summary = DepositService.Summary(db, t.Id);

        if (summary.Held <= 0)
        {
            Say.Info("There is no deposit left to refund.");
            return;
        }

        var today = DateOnly.FromDateTime(DateTime.Today);

        string? Validate(string[] vals)
        {
            if (!TryMoney(vals[0], out var amount) || MoneyRounding.Round(amount) <= 0)
                return "Enter the amount to refund as a number greater than zero.";
            if (MoneyRounding.Round(amount) > summary.Held)
                return $"That is more than the deposit still held ({Fmt.Peso(summary.Held)}).";
            if (!DateOnly.TryParse(vals[1].Trim(), CultureInfo.CurrentCulture, DateTimeStyles.None, out var date))
                return "Select the refund date.";
            if (date > today)
                return "The refund date can't be in the future.";
            return null;
        }

        var note = $"Deposit still held: {Fmt.Peso(summary.Held)}. Only the deposit that is left can be refunded.\n" +
                   "Deposit that was already used for charges, or already refunded, can't be refunded again.";

        var v = FormDialog.Ask(Owner, $"Refund deposit: {t.FullName}", "Refund",
            new[]
            {
            ("Amount to refund", summary.Held.ToString("0.##", CultureInfo.CurrentCulture)),
            ("Refund date", today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("Note", "")
            },
            Validate, note, dates: new[] { false, true, false }, latestDate: DateTime.Today);
        if (v == null) return;

        TryMoney(v[0], out var refundAmount);
        refundAmount = MoneyRounding.Round(refundAmount);
        DateOnly.TryParse(v[1].Trim(), CultureInfo.CurrentCulture, DateTimeStyles.None, out var refundDate);
        var refundNote = string.IsNullOrWhiteSpace(v[2]) ? null : v[2].Trim();

        if (!ConfirmActionDialog.Ask(Owner, "Refund deposit",
                ConfirmWording.RefundDeposit(t.FullName, refundAmount, summary.Held), "Refund")) return;

        try
        {
            using var db = AppDb.Create();   // a fresh context, so the check runs on current data
            var error = DepositService.Refund(db, t.Id, refundAmount, refundDate, refundNote);
            if (error != null)
            {
                Say.Info(error);
                Reload(t.Id);
                return;
            }
        }
        catch (Exception ex) when (ex is DbUpdateException or Microsoft.Data.Sqlite.SqliteException)
        {
            Say.Info("The refund could not be saved because the data changed at the same moment. " +
                 "Nothing was saved. Please try again.");
            return;
        }

        Reload(t.Id);
    }

    internal void EditDeposit_Click(object sender, RoutedEventArgs e)
    {
        var t = Current;
        if (t == null) return;

        DepositSummary summary;
        using (var db = AppDb.Create())
            summary = DepositService.Summary(db, t.Id);

        string? Validate(string[] vals)
        {
            if (!TryMoney(vals[0], out var amount) || MoneyRounding.Round(amount) < 0)
                return "Enter the deposit as a number, zero or more.";
            if (MoneyRounding.Round(amount) == summary.Held)
                return "That is the same as the current deposit. Enter a different amount.";
            if (!ReasonRules.IsReal(vals[1]))
                return "Please enter a reason (at least 3 letters or digits).";
            return null;
        }

        var note = $"Current deposit: {Fmt.Peso(summary.Held)} (deposit {Fmt.Peso(summary.Paid)}, " +
                   $"used {Fmt.Peso(summary.Applied)}, refunded {Fmt.Peso(summary.Refunded)}).\n" +
                   "Use this to correct a deposit that was entered wrongly. The change is saved in Change history. " +
                   "To give money back to the tenant, use Refund deposit instead.";

        var v = FormDialog.Ask(Owner, $"Edit deposit: {t.FullName}", "Save changes",
            new[]
            {
            ("New deposit balance", summary.Held.ToString("0.##", CultureInfo.CurrentCulture)),
            ("Reason for the change", "")
            },
            Validate, note);
        if (v == null) return;

        TryMoney(v[0], out var newDeposit);

        // The Rent Control Act (RA 9653, Section 7) limits the deposit for a covered unit. Move in and Edit stay already ask
        // before going over it, so Edit deposit asks too. It only warns: the Owner can continue, and what was acknowledged
        // is added to the reason in Change history.
        var reason = v[1];
        var rules = AppSettings.Load();
        List<(Occupancy Stay, decimal NewDeposit)> over;
        using (var db = AppDb.Create())
            over = DepositService.StaysOverDepositLimit(db, t.Id, newDeposit, rules.RentControlWarningsOn,
                                                        rules.DepositMaxMonths, rules.RentCoverageLimit);
        if (over.Count > 0)
        {
            var (stay, stayDeposit) = over[0];
            var ask = ConfirmActionDialog.YesNo(RentControlRules.DepositMessage(stayDeposit, stay.AgreedRent, rules.DepositMaxMonths),
                                                RentControlRules.DepositTitle(rules.DepositMaxMonths), Owner, "Continue");
            if (ask != MessageBoxResult.Yes) return;
            reason += " " + RentControlRules.DepositNote(stayDeposit, stay.AgreedRent, rules.DepositMaxMonths);
        }

        if (!ConfirmActionDialog.Ask(Owner, "Edit deposit",
                ConfirmWording.EditDeposit(t.FullName, summary.Held, MoneyRounding.Round(newDeposit), v[1]), "Save deposit")) return;

        try
        {
            using var db = AppDb.Create();   // a fresh context, so the check runs on current data
            var error = DepositService.SetHeldDeposit(db, t.Id, newDeposit, reason);
            if (error != null)
            {
                Say.Info(error);
                Reload(t.Id);
                return;
            }
        }
        catch (Exception ex) when (ex is DbUpdateException or Microsoft.Data.Sqlite.SqliteException)
        {
            Say.Info("The deposit could not be saved because the data changed at the same moment. " +
                 "Nothing was saved. Please try again.");
            return;
        }

        Reload(t.Id);
    }

    internal void UndoRefund_Click(object sender, RoutedEventArgs e)
    {
        var t = Current;
        if (t == null) return;

        DepositSummary summary;
        using (var db = AppDb.Create())
            summary = DepositService.Summary(db, t.Id);

        if (summary.Refunded <= 0)
        {
            Say.Info("No deposit has been refunded, so there is nothing to undo.");
            return;
        }

        string? Validate(string[] vals)
        {
            if (!TryMoney(vals[0], out var amount) || MoneyRounding.Round(amount) <= 0)
                return "Enter the amount to put back as a number greater than zero.";
            if (MoneyRounding.Round(amount) > summary.Refunded)
                return $"That is more than what was refunded ({Fmt.Peso(summary.Refunded)}).";
            if (!ReasonRules.IsReal(vals[1]))
                return "Please enter a reason (at least 3 letters or digits).";
            return null;
        }

        var note = $"Refunded so far: {Fmt.Peso(summary.Refunded)}. Use this only if a refund was recorded by mistake " +
                   "or the money was not really handed back. The amount goes back into the tenant's deposit, " +
                   "and the change is saved in Change history.";

        var v = FormDialog.Ask(Owner, $"Undo refund: {t.FullName}", "Undo refund",
            new[]
            {
            ("Amount to put back into deposit", summary.Refunded.ToString("0.##", CultureInfo.CurrentCulture)),
            ("Reason", "")
            },
            Validate, note);
        if (v == null) return;

        TryMoney(v[0], out var putBack);
        putBack = MoneyRounding.Round(putBack);

        if (!ConfirmActionDialog.Ask(Owner, "Undo refund",
                ConfirmWording.UndoRefund(t.FullName, putBack, summary.Held), "Undo refund")) return;

        try
        {
            using var db = AppDb.Create();   // a fresh context, so the check runs on current data
            var error = DepositService.UndoRefund(db, t.Id, putBack, v[1]);
            if (error != null)
            {
                Say.Info(error);
                Reload(t.Id);
                return;
            }
        }
        catch (Exception ex) when (ex is DbUpdateException or Microsoft.Data.Sqlite.SqliteException)
        {
            Say.Info("The refund could not be undone because the data changed at the same moment. " +
                 "Nothing was saved. Please try again.");
            return;
        }

        Reload(t.Id);
    }

    internal void ApplyDeposit_Click(object sender, RoutedEventArgs e)
    {
        var t = Current;
        if (t == null) return;

        DepositSummary summary;
        using (var db = AppDb.Create())
            summary = DepositService.Summary(db, t.Id);

        if (summary.Held <= 0)
        {
            Say.Info("There is no deposit left to use.");
            return;
        }
        if (t.Balance <= 0)
        {
            Say.Info("This tenant has no unpaid charges, so there is nothing to apply the deposit to.");
            return;
        }

        var today = DateOnly.FromDateTime(DateTime.Today);
        var suggested = Math.Min(summary.Held, t.Balance);

        string? Validate(string[] vals)
        {
            if (!TryMoney(vals[0], out var amount) || amount <= 0)
                return "Enter the amount to apply as a number greater than zero.";
            if (amount > summary.Held)
                return $"That is more than the deposit still held ({Fmt.Peso(summary.Held)}).";
            if (amount > t.Balance)
                return $"That is more than the unpaid balance ({Fmt.Peso(t.Balance)}).";
            if (!DateOnly.TryParse(vals[1].Trim(), CultureInfo.CurrentCulture, DateTimeStyles.None, out var date))
                return "Select the date.";
            if (date > today)
                return "The date can't be in the future.";
            return null;
        }

        var note = $"Deposit still held: {Fmt.Peso(summary.Held)}. Unpaid balance: {Fmt.Peso(t.Balance)}.\n" +
                   "It is paid against the oldest unpaid charges first, and recorded as a payment with the method \"Deposit\".";

        var v = FormDialog.Ask(Owner, $"Apply deposit: {t.FullName}", "Apply",
            new[]
            {
            ("Amount to apply", suggested.ToString("0.##", CultureInfo.CurrentCulture)),
            ("Date", today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("Note", "")
            },
            Validate, note, dates: new[] { false, true, false }, latestDate: DateTime.Today);
        if (v == null) return;

        TryMoney(v[0], out var applyAmount);
        DateOnly.TryParse(v[1].Trim(), CultureInfo.CurrentCulture, DateTimeStyles.None, out var applyDate);
        var remarks = string.IsNullOrWhiteSpace(v[2]) ? "Deposit applied" : "Deposit applied - " + v[2].Trim();

        if (!ConfirmActionDialog.Ask(Owner, "Apply deposit",
                ConfirmWording.ApplyDeposit(t.FullName, MoneyRounding.Round(applyAmount), summary.Held, t.Balance), "Apply deposit")) return;

        try
        {
            using var db = AppDb.Create();   // a fresh context, so the check runs on current data
            var error = DepositService.Apply(db, t.Id, MoneyRounding.Round(applyAmount), applyDate, remarks);
            if (error != null)
            {
                Say.Info(error);
                return;
            }
        }
        catch (Exception ex) when (ex is DbUpdateException or Microsoft.Data.Sqlite.SqliteException)
        {
            Say.Info("The deposit could not be applied because the data changed at the same moment. " +
                 "Nothing was saved. Please try again.");
            return;
        }

        Reload(t.Id);
    }

    internal void MoveIn_Click(object sender, RoutedEventArgs e)
    {
        var t = Current;
        if (t == null) return;

        using var db = AppDb.Create();

        var today = StayQueries.Today;

        // Only beds that are free are offered: one somebody is in, or has booked for later, is not listed at all.
        // Listed by floor, then room, then bed.
        var taken = BedListRules.TakenBedIds(db, today);
        var beds = BedListRules.Order(db.Beds
                .Include(b => b.Room)
                .Where(b => b.IsActive && b.Room.IsActive && !b.IsMaintenance && !b.Room.IsMaintenance && !taken.Contains(b.Id))
                .ToList())
            .Select(b => BedChoice.From(b))
            .ToList();

        if (beds.Count == 0)
        {
            Say.Info("There is no free bed to move into. Beds that are occupied or booked are not listed. " +
                     "Add a bed, end a stay, or end maintenance on the Rooms & Beds page.");
            return;
        }

        var overlapAccepted = false;   // the tenant has another stay on the same days and the warning was accepted
        var result = StayDialog.AskMoveIn(Owner, t.FullName, beds, r =>
        {
            overlapAccepted = false;
            using var check = AppDb.Create();
            var proposed = new StayRange(0, r.Date, r.MoveOut);

            var bedConflicts = StayConflicts.ForBed(check, r.BedId, proposed);
            if (bedConflicts.Count > 0)
                return "This move-in cannot be saved because the bed is already taken for part of that period. Choose different dates or a different bed. " +
                       "A move-out date is the tenant's last day, so the next tenant can move in the day after.\n\n" + StayConflicts.Describe(bedConflicts);

            // The tenant's own stays: warn, never block. The owner may know the overlap is right, and it is marked
            // as an exception in the change history.
            var tenantConflicts = StayConflicts.ForTenant(check, t.Id, proposed);
            if (tenantConflicts.Count > 0)
            {
                var ask = ConfirmActionDialog.YesNo(StayOverlapRules.MoveInWarning(StayConflicts.Describe(tenantConflicts)),
                                                    "Overlapping stays", confirmText: "Move in anyway");
                if (ask != MessageBoxResult.Yes) return StayOverlapRules.MoveInNotAccepted;
                overlapAccepted = true;
            }

            return null;
        });
        if (result == null) return;

        var occupancy = new Occupancy
        {
            TenantId = t.Id,
            BedId = result.BedId,
            MoveInDate = result.Date,
            MoveOutDate = result.MoveOut,
            AgreedRent = result.Rent,
            Deposit = result.Deposit
        };
        // The stay and its history entry are saved as one unit: if anything fails in between, neither is kept.
        using (var transaction = db.Database.CurrentTransaction == null ? db.Database.BeginTransaction() : null)
        {
            db.Occupancies.Add(occupancy);
            db.SaveChanges();   // gives the stay its id for the history entry

            AuditService.Record(db, "Stay", occupancy.Id, t.Id, "Created", null,
                                StayEditService.Summary(db, occupancy), "New move-in", overlapAccepted);
            db.SaveChanges();
            transaction?.Commit();
        }

        Reload(t.Id);
    }

    internal void MoveOut_Click(object sender, RoutedEventArgs e)
    {
        var t = Current;
        if (t?.OccupancyId == null || t.ActiveMoveIn == null) return;

        var today = StayQueries.Today;
        // A reservation has not started yet, so cancelling it cancels the stay instead of ending it.
        if (t.ActiveMoveIn.Value > today)
        {
            CancelReservation(t);
            return;
        }

        // Every stay of this tenant that has started and has not ended before today.
        // Usually one. More only when overlapping stays were recorded.
        List<Occupancy> current;
        using (var load = AppDb.Create())
        {
            current = load.Occupancies.AsNoTracking()
                .Where(o => o.TenantId == t.Id && o.MoveInDate <= today
                            && (o.MoveOutDate == null || o.MoveOutDate >= today))
                .OrderBy(o => o.MoveInDate)
                .ToList();
        }
        if (current.Count == 0) return;

        var note = "Choose today to move the tenant out now, or a later date to schedule the move-out. " +
                   "The move-out date is their last day in the bed, and it is still billed. " +
                   "A scheduled tenant stays listed as Staying until that day, is Moving out on that day, and is Moved out the day after.";
        var planned = current.Max(o => o.MoveOutDate);
        if (planned != null && planned.Value > today)
            note += $"\nA move-out date is already set: {Fmt.Date(planned.Value)}. Choosing today moves them out now instead.";
        if (current.Count > 1)
            note += $"\nThis tenant has {current.Count} current stays. All of them will end on the date you choose.";
        if (t.Balance > 0)
            note += $"\nNote: this tenant still has an unpaid balance of {Fmt.Peso(t.Balance)}.";

        var date = StayDialog.AskMoveOut(Owner, t.FullName, current.Max(o => o.MoveInDate), DateOnly.MaxValue, note);
        if (date == null) return;

        foreach (var stay in current)
            if (!EndStay(stay.Id, date.Value, t.FullName)) break;

        Reload(t.Id);
    }

    // Ends one stay on the given date. Returns false if the administrator should stop (cancelled or blocked).
    private bool EndStay(int occupancyId, DateOnly date, string tenantName)
    {
        using var db = AppDb.Create();
        var occupancy = db.Occupancies.Find(occupancyId);
        if (occupancy == null) return true;
        var today = StayQueries.Today;
        if (occupancy.MoveOutDate == date)
        {
            // The date is not changing. If it is today or earlier, pressing Move out confirms the tenant has left.
            if (date <= today && occupancy.MovedOutOn == null)
            {
                occupancy.MovedOutOn = today;
                AuditService.Record(db, "Stay", occupancy.Id, occupancy.TenantId, "MovedOut",
                                    null, StayEditService.DateText(today), "Move-out confirmed");
                db.SaveChanges();
            }
            return true;   // already ends on that day
        }

        // Only a date that creates or lengthens an overlap is stopped. Ending a stay sooner, or ending one
        // that already overlaps another stay, is always allowed: it can only make an overlap smaller.
        var worse = StayConflicts.NewOnBed(db, occupancy, occupancy.BedId,
                                           new StayRange(occupancy.Id, occupancy.MoveInDate, date));
        if (worse.Count > 0)
        {
            var open = ConfirmActionDialog.YesNo(
                "This move-out date cannot be applied because it would overlap another stay on the same bed.\n\n" +
                StayConflicts.Describe(worse) +
                "\n\nOpen Edit stay, where the overlap can be recorded as an exception?",
                "Move out", confirmText: "Open Edit stay");
            if (open == MessageBoxResult.Yes) EditStay(occupancy.Id);
            return false;
        }

        var proposedEdit = StayEditService.Snapshot(occupancy);
        proposedEdit.MoveOut = date;
        var report = StayImpact.Analyze(db, occupancy, proposedEdit);
        if (report.BlockedText() is string blocked)
        {
            Say.Info(blocked, Owner);
            return false;
        }
        if (report.HasBillingImpact && !ImpactDialog.Confirm(Owner, tenantName, report.ToText(), "Save move-out"))
            return false;

        var before = occupancy.MoveOutDate;
        var moveOutReason = before == null ? "Move-out recorded" : "Move-out date changed";
        occupancy.MoveOutDate = date;
        AuditService.Record(db, "Stay", occupancy.Id, occupancy.TenantId, "MoveOutDate",
                            StayEditService.DateText(before), StayEditService.DateText(date),
                            moveOutReason);

        // A move-out dated today or earlier means the tenant has left, so they are Moved out at once.
        // A later date is only a schedule: they stay listed as Staying until that day.
        occupancy.MovedOutOn = date <= today ? today : null;
        if (occupancy.MovedOutOn != null)
            AuditService.Record(db, "Stay", occupancy.Id, occupancy.TenantId, "MovedOut",
                                null, StayEditService.DateText(today), "Move-out confirmed");

        var billingDone = RentRecalculation.Apply(db, report.RentPlan, occupancy, moveOutReason);
        billingDone.AddRange(RentRestore.VoidedMonthNotes(db, occupancy, new StayRange(occupancy.Id, occupancy.MoveInDate, before)));
        foreach (var billPlan in report.UtilityPlans)
            billingDone.AddRange(UtilityRecalculation.Apply(db, billPlan, moveOutReason));
        db.SaveChanges();

        if (billingDone.Count > 0)
            Say.Info("The move-out was saved. Billing changes and notes:\n\n" + string.Join("\n\n", billingDone));
        return true;
    }

    // Cancels a stay that was entered by mistake (it is kept, never deleted). The rules live in StayActions, shared with Rooms & Beds.
    internal void CancelStay(int stayId)
    {
        var t = Current;
        if (t == null || t.Stays.All(s => s.Id != stayId)) return;

        StayActions.CancelStay(Owner, stayId, () => Reload(t.Id));
    }

    // Cancelling a reservation cancels a stay, so it follows the same rules as Cancel this stay (see StayActions):
    // Owners only, a reason and the password. The stay is kept, marked as Cancelled.
    private void CancelReservation(TenantRow t)
    {
        if (!Session.IsOwner)
        {
            Say.Info("Only an Owner can cancel a reservation. Ask an Owner to do it.");
            return;
        }

        StayActions.CancelStay(Owner, t.OccupancyId!.Value, () => Reload(t.Id));
    }
}
