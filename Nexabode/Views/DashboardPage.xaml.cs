using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.EntityFrameworkCore;
using Nexabode.Data;
using Nexabode.Models;
using Nexabode.Services;

namespace Nexabode.Views;

public partial class DashboardPage : Page
{
    private record CalEvent(DateOnly Date, string Kind, string Title, string Detail, decimal? Amount);
    // 'When' is the moment the action was done. 'HasTime' is false only for payments recorded before the
    // history kept them, where just the payment date is known.
    private record ActivityItem(DateTime When, bool HasTime, string Title, string Detail, decimal? Amount, string Tone,
                                Wpf.Ui.Controls.SymbolRegular Icon);

    private DateOnly _month;       // first day of the month shown in the calendar
    private DateOnly _selected;    // the highlighted day
    private List<CalEvent> _events = new();

    public DashboardPage()
    {
        InitializeComponent();

        // The summary boxes open the page behind their number.
        LinkCard(OccupancyCard, typeof(RoomsPage), "Open Rooms & Beds");
        LinkCard(CollectedCard, typeof(PaymentsPage), "Open Payments");
        LinkCard(OutstandingCard, typeof(BillingPage), "Open Billing Charges");
        Loaded += (_, _) => Setup();
    }

    private static Brush Res(string key) => (Brush)Application.Current.FindResource(key);

    private void Go(Type page) => (Window.GetWindow(this) as MainWindow)?.NavigateTo(page);

    private void AddTenant_Click(object sender, RoutedEventArgs e) => Go(typeof(TenantsPage));
    private void RecordPayment_Click(object sender, RoutedEventArgs e)
    {
        PaymentsPage.OpenFormOnLoad = true;   // the Payments page opens the Record payment window itself
        Go(typeof(PaymentsPage));
    }
    private void GenerateRent_Click(object sender, RoutedEventArgs e) => Go(typeof(RentBillingPage));
    private void AddUtility_Click(object sender, RoutedEventArgs e) => Go(typeof(UtilityBillsPage));

    // ---------- Setup reminder ----------

    // "Remind me later" lasts until the app is opened again.
    private static bool _setupHidden;

    // 'Urgent' steps are the first-time setup; the rest are gentle tips.
    private sealed record SetupStep(string Line, string Why, string Button, Func<bool> Do, bool Urgent,
                                    string? SecondaryButton = null, Action? Secondary = null);

    private SetupStep? _nextStep;

    private void ShowSetupCard()
    {
        var steps = new List<SetupStep>();

        if (Session.IsOwner && !AuthService.HasEmergencyKey())
            steps.Add(new SetupStep("Save your Owner recovery key",
                "It is the only way back in if an Owner forgets their password.",
                "Save my recovery key",
                () => RecoveryCodeDialog.OfferIfMissing(Window.GetWindow(this)), Urgent: true));

        if (BackupReminder.IsDue)
        {
            var days = BackupReminder.DaysSinceBackup();
            steps.Add(days == null
                ? new SetupStep("Make your first backup",
                    "Your records live only on this computer. A backup protects them if it breaks or is lost.",
                    "Go to backup settings", GoToSettings, Urgent: true)
                : new SetupStep($"Your last backup was {Fmt.Count(days.Value, "day")} ago",
                    "Make a fresh one so your recent records are protected.",
                    "Go to backup settings", GoToSettings, Urgent: false));
        }

        // Optional tips (such as adding a second Owner) are not shown here. They live on the Notifications page.

        SetupRows.Children.Clear();
        _nextStep = steps.Count > 0 ? steps[0] : null;
        if (_nextStep == null || _setupHidden)
        {
            SetupCard.Visibility = Visibility.Collapsed;
            return;
        }

        // The banner leads with the first thing to do and why; anything else waiting is mentioned below it.
        var first = steps[0];
        var urgent = steps.Any(x => x.Urgent);
        if (urgent)
        {
            SetupCard.Background = Res("WarningSoftBrush");
            SetupCard.BorderBrush = Res("WarningBrush");
            SetupIcon.Foreground = Res("WarningBrush");
            SetupIcon.Symbol = Wpf.Ui.Controls.SymbolRegular.ShieldError24;
            SetupCard.Resources["SetupAccent"] = new SolidColorBrush(Color.FromRgb(0xB4, 0x53, 0x09));   // deep amber, readable with white text
        }
        else
        {
            SetupCard.Background = Res("InfoSoftBrush");
            SetupCard.BorderBrush = Res("InfoBrush");
            SetupIcon.Foreground = Res("InfoBrush");
            SetupIcon.Symbol = Wpf.Ui.Controls.SymbolRegular.Shield24;
            SetupCard.Resources["SetupAccent"] = new SolidColorBrush(Color.FromRgb(0x03, 0x69, 0xA1));   // deep blue
        }
        SetupTitle.Text = first.Line;
        SetupSubtitle.Text = first.Why;

        foreach (var step in steps.Skip(1))
            SetupRows.Children.Add(new TextBlock
            {
                Text = "Also: " + step.Line,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 0),
                Foreground = Res("AppTextBrush")
            });

        SetupPrimary.Content = _nextStep.Button;
        SetupSecondary.Content = _nextStep.SecondaryButton;
        SetupSecondary.Visibility = _nextStep.SecondaryButton == null ? Visibility.Collapsed : Visibility.Visible;
        SetupCard.Visibility = Visibility.Visible;
    }

    // Does the first thing still to do; a finished step drops off the list.
    private void SetupPrimary_Click(object sender, RoutedEventArgs e)
    {
        _nextStep?.Do();
        ShowSetupCard();
    }

    private void SetupSecondary_Click(object sender, RoutedEventArgs e)
    {
        _nextStep?.Secondary?.Invoke();
        ShowSetupCard();
    }

    private bool GoToSettings()
    {
        SettingsPage.PendingTab = "Data";   // the setup steps that lead here are about backups
        Go(typeof(SettingsPage));
        return false;
    }

    private void HideSetup_Click(object sender, RoutedEventArgs e)
    {
        _setupHidden = true;
        SetupCard.Visibility = Visibility.Collapsed;
    }

    private void Setup()
    {
        var now = DateTime.Now;
        var greeting = now.Hour < 12 ? "Good morning" : now.Hour < 18 ? "Good afternoon" : "Good evening";
        Header.Subtitle = $"{greeting}. {now.ToString("dddd, MMMM d, yyyy", CultureInfo.CurrentCulture)}";

        var today = DateOnly.FromDateTime(DateTime.Today);
        _month = new DateOnly(today.Year, today.Month, 1);
        _selected = today;

        LoadStats();
        LoadProgress();
        ShowSetupCard();
        LoadActivity();
        BuildCalendar();
    }

    // ---------- Stat cards ----------

    private void LoadStats()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var lastStart = monthStart.AddMonths(-1);

        using var db = AppDb.Create();

        var totalBeds = db.Beds.Count(b => b.IsActive && b.Room.IsActive && !b.IsMaintenance && !b.Room.IsMaintenance);
        var occupied = db.Occupancies.CurrentOrUpcoming().Select(o => o.BedId).Distinct().Count();
        var vacant = Math.Max(0, totalBeds - occupied);
        var rate = totalBeds == 0 ? 0 : occupied * 100.0 / totalBeds;

        // Never show 100% while a bed is still vacant.
        var shownRate = occupied >= totalBeds
            ? rate
            : Math.Min(99, Math.Round(rate, MidpointRounding.AwayFromZero));

        // Occupancy and occupied beds said the same thing twice, so they are one figure now.
        OccupancyCard.Value = totalBeds == 0 ? "No beds yet" : $"{occupied} of {Fmt.Count(totalBeds, "bed")}";
        OccupancyCard.Caption = totalBeds == 0
            ? "Add rooms and beds to begin"
            : $"{shownRate:0}% full, {vacant} available";
        OccupancyCard.Tone = "Info";

        // Money is summed in C# because SQLite can't add up decimal columns.
        var payments = db.Payments.Where(p => p.PaymentDate >= lastStart && !p.IsVoided).ToList();
        var thisMonth = payments.Where(p => p.PaymentDate >= monthStart).Sum(p => p.Amount);
        var lastMonth = payments.Where(p => p.PaymentDate < monthStart).Sum(p => p.Amount);

        CollectedCard.Value = Fmt.Peso(thisMonth);
        if (lastMonth <= 0)
        {
            CollectedCard.Caption = thisMonth > 0 ? "No payments last month" : "No payments yet";
            CollectedCard.Tone = "Neutral";
        }
        else
        {
            var change = (double)((thisMonth - lastMonth) / lastMonth * 100);
            CollectedCard.Caption = $"{(change >= 0 ? "↑" : "↓")} {Math.Abs(change):0}% vs last month";
            CollectedCard.Tone = change >= 0 ? "Success" : "Warning";
        }

        var charges = db.Charges.Include(c => c.Allocations).ToList();
        var openBalances = charges
            .Select(c => new { c.DueDate, Balance = c.Amount - c.Allocations.Sum(a => a.AmountApplied) })
            .Where(x => x.Balance > 0)
            .ToList();
        var overdueCount = openBalances.Count(x => x.DueDate < today);

        OutstandingCard.Value = Fmt.Peso(openBalances.Sum(x => x.Balance));
        OutstandingCard.Caption = overdueCount > 0 ? Fmt.Count(overdueCount, "overdue charge") : "Nothing overdue";
        OutstandingCard.Tone = overdueCount > 0 ? "Danger" : "Success";
    }

    // ---------- This month's progress ----------

    // A slim summary for the current month. Every step is worked out from the records, so it ticks itself when the
    // action is done (rent generated, a bill split, a payment recorded, a backup made). Only what is still open is
    // listed, as small chips you can click; when everything is done the card shrinks to one quiet line.
    private void LoadProgress()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        List<ProgressStep> steps;
        using (var db = AppDb.Create())
            steps = MonthProgress.Build(db, today);

        var (done, total) = MonthProgress.Count(steps);
        var monthName = today.ToString("MMMM", CultureInfo.CurrentCulture);
        var allDone = total > 0 && done == total;

        ProgressTitle.Text = allDone ? $"{monthName} is all done \u2713" : $"{monthName} progress";
        ProgressSummary.Text = allDone || total == 0 ? "" : $"{done} of {total} done";

        // The bar: the green part is done / total of the width.
        ProgressDoneColumn.Width = new GridLength(done, GridUnitType.Star);
        ProgressTodoColumn.Width = new GridLength(Math.Max(0, total - done), GridUnitType.Star);
        ProgressTrack.Visibility = allDone || total == 0 ? Visibility.Collapsed : Visibility.Visible;

        // Only what still needs doing (optional steps stay out of the way).
        ProgressList.Children.Clear();
        foreach (var step in steps.Where(s => !s.Done && !s.Optional))
            ProgressList.Children.Add(BuildProgressChip(step));
        ProgressList.Visibility = ProgressList.Children.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private UIElement BuildProgressChip(ProgressStep step)
    {
        var text = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontSize = 13 };
        text.Inlines.Add(new System.Windows.Documents.Run(step.Title)
        {
            FontWeight = FontWeights.SemiBold,
            Foreground = Res("AppTextBrush")
        });
        text.Inlines.Add(new System.Windows.Documents.Run("  " + step.Detail) { Foreground = Res("AppSecondaryBrush") });

        var chip = new Border
        {
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(12, 5, 12, 6),
            Margin = new Thickness(0, 0, 8, 6),
            Background = Brushes.Transparent,
            BorderBrush = Res("AppBorderBrush"),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            ToolTip = step.OpenLabel,
            Child = text
        };

        System.Windows.Automation.AutomationProperties.SetName(chip,
            $"{step.Title}: {step.Detail}. Not done. {step.OpenLabel}");

        chip.MouseLeftButtonUp += (_, _) => OpenProgressTarget(step.Target);
        return chip;
    }

    private void OpenProgressTarget(NoticeTarget target)
    {
        switch (target)
        {
            case NoticeTarget.RentBilling: Go(typeof(RentBillingPage)); break;
            case NoticeTarget.UtilityBills: Go(typeof(UtilityBillsPage)); break;
            case NoticeTarget.BillingCharges: Go(typeof(BillingPage)); break;
            case NoticeTarget.Payments: Go(typeof(PaymentsPage)); break;
            case NoticeTarget.Tenants: Go(typeof(TenantsPage)); break;
            case NoticeTarget.Settings: GoToSettings(); break;
        }
    }

    // ---------- Calendar ----------

    private void PrevMonth_Click(object sender, RoutedEventArgs e) => ChangeMonth(_month.AddMonths(-1));
    private void NextMonth_Click(object sender, RoutedEventArgs e) => ChangeMonth(_month.AddMonths(1));

    private void Today_Click(object sender, RoutedEventArgs e)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        _selected = today;
        ChangeMonth(new DateOnly(today.Year, today.Month, 1));
    }

    private void ChangeMonth(DateOnly newMonth)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        _month = newMonth;
        _selected = (today.Year == newMonth.Year && today.Month == newMonth.Month) ? today : newMonth;
        BuildCalendar();
    }

    private void BuildCalendar()
    {
        var last = _month.AddMonths(1).AddDays(-1);
        MonthTitle.Text = _month.ToString("MMMM yyyy", CultureInfo.CurrentCulture);
        _events = LoadMonthEvents(_month, last);
        RenderDays();
        ShowDay(_selected);
    }

    private List<CalEvent> LoadMonthEvents(DateOnly first, DateOnly last)
    {
        var events = new List<CalEvent>();
        using var db = AppDb.Create();

        var charges = db.Charges
    .Include(c => c.Allocations)
    .Include(c => c.Occupancy).ThenInclude(o => o.Tenant)
    .Where(c => c.DueDate >= first && c.DueDate <= last)
    .ToList();
        foreach (var c in charges)
        {
            var balance = c.Amount - c.Allocations.Sum(a => a.AmountApplied);
            events.Add(new CalEvent(
                c.DueDate,
                c.ChargeType == ChargeType.Rent ? "Rent due" : "Utility",
                c.Occupancy.Tenant.FullName,
                $"{c.Description ?? c.ChargeType.ToString()}, " + (balance <= 0 ? "fully paid" : $"{Fmt.Peso(balance)} remaining"),
                c.Amount));
        }

        var payments = db.Payments
    .Include(p => p.Tenant)
    .Where(p => p.PaymentDate >= first && p.PaymentDate <= last && !p.IsVoided)
    .ToList();
        foreach (var p in payments)
            events.Add(new CalEvent(p.PaymentDate, "Payment", p.Tenant.FullName,
                p.Method ?? "Payment received", p.Amount));

        var stays = db.Occupancies
            .Include(o => o.Tenant)
            .Include(o => o.Bed).ThenInclude(b => b.Room)
            .ToList();
        foreach (var s in stays)
        {
            var bed = $"{s.Bed.Room.RoomName} / {s.Bed.BedLabel}";
            if (s.MoveInDate >= first && s.MoveInDate <= last)
                events.Add(new CalEvent(s.MoveInDate, "Move", s.Tenant.FullName, $"Moves in to {bed}", null));
            if (s.MoveOutDate is DateOnly mo && mo >= first && mo <= last)
                events.Add(new CalEvent(mo, "Move", s.Tenant.FullName, $"Moves out of {bed}", null));
        }

        return events;
    }

    private static string KindKey(string kind) => kind switch
    {
        "Rent due" => "Warning",
        "Payment" => "Success",
        "Utility" => "Info",
        _ => "Occupied"
    };

    private void RenderDays()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        DayGrid.Children.Clear();

        var offset = ((int)_month.DayOfWeek + 6) % 7;   // Monday-first
        for (var i = 0; i < offset; i++)
            DayGrid.Children.Add(new Border { Height = 40 });

        var days = DateTime.DaysInMonth(_month.Year, _month.Month);
        for (var d = 1; d <= days; d++)
        {
            var date = new DateOnly(_month.Year, _month.Month, d);
            var kinds = _events.Where(e => e.Date == date).Select(e => e.Kind).ToList();
            DayGrid.Children.Add(MakeDayCell(date, date == today, date == _selected, kinds));
        }
    }

    private Border MakeDayCell(DateOnly date, bool isToday, bool isSelected, List<string> kinds)
    {
        var number = new TextBlock
        {
            Text = date.Day.ToString(),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = kinds.Count > 0 ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = isToday ? Brushes.White : Res("AppTextBrush")
        };

        var circle = new Border
        {
            Width = 30,
            Height = 30,
            CornerRadius = new CornerRadius(15),
            Background = isToday ? Res("AppPrimaryStrongBrush")
                       : isSelected ? Res("AppBorderBrush")
                       : Brushes.Transparent,
            Child = number
        };

        var dots = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 3, 0, 0),
            Height = 6
        };
        // One small round dot per kind of event on that day, in the same colors as the legend.
        foreach (var kind in kinds.Distinct())
            dots.Children.Add(new Border
            {
                Width = 6,
                Height = 6,
                CornerRadius = new CornerRadius(3),
                Margin = new Thickness(1.5, 0, 1.5, 0),
                Background = Res(KindKey(kind) + "Brush")
            });

        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        stack.Children.Add(circle);
        stack.Children.Add(dots);

        var cell = new Border
        {
            Height = 40,
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            Child = stack
        };
        cell.MouseLeftButtonUp += (_, _) =>
        {
            _selected = date;
            RenderDays();
            ShowDay(date);
        };
        return cell;
    }

    // A busy day shows its first few entries; "+N more" opens the rest, "Show less" folds them again.
    private const int DayPreviewCount = 3;

    private void ShowDay(DateOnly date, bool showAll = false)
    {
        DayDetailTitle.Text = date.ToString("dddd, MMMM d", CultureInfo.CurrentCulture);
        DayDetailList.Children.Clear();

        var items = _events.Where(e => e.Date == date).ToList();
        if (items.Count == 0)
        {
            DayDetailList.Children.Add(new TextBlock
            {
                Text = "Nothing scheduled on this day.",
                Style = (Style)FindResource("MutedText")
            });
            return;
        }

        var hidden = showAll ? 0 : Math.Max(0, items.Count - DayPreviewCount);
        foreach (var item in items.Take(items.Count - hidden))
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var bar = new Border
            {
                Width = 4,
                CornerRadius = new CornerRadius(2),
                Margin = new Thickness(0, 0, 10, 0),
                Background = Res(KindKey(item.Kind) + "Brush")
            };

            var text = new StackPanel();
            text.Children.Add(new TextBlock
            {
                Text = item.Title,
                FontWeight = FontWeights.SemiBold,
                Foreground = Res("AppTextBrush")
            });
            text.Children.Add(new TextBlock
            {
                Text = $"{item.Kind}: {item.Detail}",
                Style = (Style)FindResource("MutedText")
            });
            Grid.SetColumn(text, 1);

            row.Children.Add(bar);
            row.Children.Add(text);

            if (item.Amount is decimal amount)
            {
                var money = new TextBlock
                {
                    Text = Fmt.Peso(amount),
                    FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Res("AppTextBrush")
                };
                Grid.SetColumn(money, 2);
                row.Children.Add(money);
            }

            DayDetailList.Children.Add(row);
        }

        if (items.Count > DayPreviewCount)
        {
            var more = new TextBlock
            {
                Text = hidden > 0 ? $"+{hidden} more" : "Show less",
                Foreground = Res("AppPrimaryBrush"),
                FontWeight = FontWeights.SemiBold,
                Cursor = Cursors.Hand,
                Margin = new Thickness(14, 2, 0, 0),
                ToolTip = hidden > 0 ? "Show every entry for this day" : "Show fewer entries"
            };
            System.Windows.Automation.AutomationProperties.SetName(more,
                hidden > 0 ? $"Show {Fmt.Count(hidden, "more entry", "more entries")}" : "Show fewer entries");
            more.MouseLeftButtonUp += (_, _) => ShowDay(date, showAll: hidden > 0);
            DayDetailList.Children.Add(more);
        }
    }

    // ---------- Recent activity ----------

    private void LinkCard(FrameworkElement card, Type page, string tip)
    {
        card.Cursor = Cursors.Hand;
        card.ToolTip = tip;
        card.MouseLeftButtonUp += (_, _) => (Window.GetWindow(this) as MainWindow)?.NavigateTo(page);
    }

    // Recent activity = the latest things actually DONE in the system, newest first. It reads the change history,
    // which stamps every action with the moment it happened, so a move-out entered today is on top even when
    // its move-out date is last week or next week. Payments made before the history recorded them are added
    // by their payment date so nothing from before this version goes missing.
    private void LoadActivity()
    {
        var now = Clock.Now;
        var items = new List<ActivityItem>();

        using var db = AppDb.Create();

        // Sign-ins, reminders and archiving are left out here (the loop below would skip them anyway), so that a busy
        // week of them can never push real activity out of the 400 newest records.
        var entries = db.AuditLog.AsNoTracking()
            .Where(a => a.EntityType != "Security" && a.EntityType != "Reminder"
                        && a.Field != "Archived" && a.Field != "Unarchived")
            .OrderByDescending(a => a.Id).Take(400).ToList();
        var events = AuditWording.Group(entries.Select(a => new AuditItem(
            a.Id, a.ChangedAt, a.Administrator, a.EntityType, a.Field, a.OldValue, a.NewValue,
            a.Reason, a.IsConflictException, a.TenantId, a.EntityId)));

        var tenantNames = db.Tenants.AsNoTracking().ToDictionary(t => t.Id, t => t.FullName);
        var stays = db.Occupancies.AsNoTracking()
            .Include(o => o.Bed).ThenInclude(b => b.Room)
            .ToDictionary(o => o.Id, o => $"{o.Bed.Room.RoomName} / {o.Bed.BedLabel}");
        var payments = db.Payments.AsNoTracking()
            .ToDictionary(p => p.Id, p => (p.Amount, p.Method));

        string Who(HistoryEvent e) =>
            e.TenantId is int id && tenantNames.TryGetValue(id, out var n) ? n : "";
        string WhoWhere(HistoryEvent e)
        {
            var who = Who(e);
            var where = e.EntityType == "Stay" && stays.TryGetValue(e.EntityId, out var b) ? b : "";
            return who == "" ? where : where == "" ? who : $"{who}, {where}";
        }

        // A move-out is saved as two records (the date, then the confirmation). Show it once.
        var movedOut = events.Where(e => e.AllFields.Contains("Stay/MovedOut")).ToList();

        void Add(HistoryEvent e, string title, string detail, decimal? amount, string tone,
                 Wpf.Ui.Controls.SymbolRegular icon) =>
            items.Add(new ActivityItem(e.When, true, title, detail, amount, tone, icon));

        // "Ana Cruz: the sentence", and "(+2 more)" when the same action changed other things too.
        string Joined(HistoryEvent e)
        {
            var more = e.Details.Count > 0 ? $" (+{e.Details.Count} more)" : "";
            return (Who(e) == "" ? e.Title : Who(e) + ": " + e.Title) + more;
        }
        // "Room added: Room 101" becomes "Room 101".
        static string AfterColon(string title)
        {
            var i = title.IndexOf(": ", StringComparison.Ordinal);
            return i < 0 ? title : title[(i + 2)..];
        }
        static decimal Money(string? text) =>
            decimal.TryParse((text ?? "").Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var m) ? m : 0m;

        foreach (var e in events)
        {
            // Sign-in, password and account changes stay in Settings > Change history only.
            if (e.Category is "Account" or "Security") continue;
            // Archiving and reminders are housekeeping, not something that happened to the house.
            if (AuditWording.IsHousekeeping(e.EntityType, e.Field)) continue;
            var fields = e.AllFields;

            // ----- Payments -----
            if (fields.Contains("Payment/Recorded") && payments.TryGetValue(e.EntityId, out var made))
            {
                var fromDeposit = made.Method == "Deposit";
                Add(e, fromDeposit ? "Deposit applied" : "Payment received",
                    Who(e) + (fromDeposit || string.IsNullOrWhiteSpace(made.Method) ? "" : $" ({made.Method})"),
                    made.Amount, "Success", Wpf.Ui.Controls.SymbolRegular.Money24);
            }
            else if (fields.Contains("Payment/Voided"))
                Add(e, "Payment voided", Who(e),
                    payments.TryGetValue(e.EntityId, out var gone) ? gone.Amount : null,
                    "Danger", Wpf.Ui.Controls.SymbolRegular.Warning24);
            else if (e.EntityType == "Payment" && fields.Any(f => f is "Payment/Payment date" or "Payment/Method"
                                                                  or "Payment/Reference no." or "Payment/Remarks"))
                Add(e, "Payment edited", Joined(e),
                    payments.TryGetValue(e.EntityId, out var edited) ? edited.Amount : null,
                    "Info", Wpf.Ui.Controls.SymbolRegular.Edit24);

            // ----- Stays -----
            else if (fields.Contains("Stay/MovedOut"))
                Add(e, "Tenant moved out", WhoWhere(e), null, "Neutral", Wpf.Ui.Controls.SymbolRegular.PersonArrowLeft24);
            else if (fields.Contains("Stay/MoveOutDate"))
            {
                if (movedOut.Any(m => m.TenantId == e.TenantId && Math.Abs((m.When - e.When).TotalSeconds) <= 5))
                    continue;   // already shown as "Tenant moved out"
                var cancelled = e.Reason.StartsWith("Reservation cancelled", StringComparison.OrdinalIgnoreCase);
                Add(e, cancelled ? "Reservation cancelled" : "Move-out scheduled", WhoWhere(e), null, "Neutral",
                    Wpf.Ui.Controls.SymbolRegular.PersonArrowLeft24);
            }
            else if (fields.Contains("Stay/Created"))
                Add(e, "Tenant moved in", WhoWhere(e), null, "Occupied", Wpf.Ui.Controls.SymbolRegular.PersonArrowRight24);
            else if (fields.Contains("Stay/Removed") || fields.Contains("Stay/Cancelled"))
                Add(e, "Stay removed", Who(e), null, "Neutral", Wpf.Ui.Controls.SymbolRegular.PersonArrowLeft24);

            // ----- Deposits (kept on the stay, but they are money events) -----
            else if (fields.Contains("Stay/DepositRefunded") &&
                     (e.Reason.StartsWith("Deposit refunded", StringComparison.OrdinalIgnoreCase) ||
                      e.Reason.StartsWith("Refund undone", StringComparison.OrdinalIgnoreCase)))
            {
                var moved = Math.Abs(e.Records.Where(r => r.Field == "DepositRefunded")
                                              .Sum(r => Money(r.NewValue) - Money(r.OldValue)));
                var undone = e.Reason.StartsWith("Refund undone", StringComparison.OrdinalIgnoreCase);
                Add(e, undone ? "Deposit refund undone" : "Deposit refunded", Who(e), moved,
                    undone ? "Info" : "Warning", Wpf.Ui.Controls.SymbolRegular.Money24);
            }
            else if (fields.Contains("Stay/Deposit") && e.Reason.StartsWith("Deposit edited", StringComparison.OrdinalIgnoreCase))
                Add(e, "Deposit edited", Joined(e), null, "Info", Wpf.Ui.Controls.SymbolRegular.Edit24);

            // ----- Tenants -----
            else if (fields.Contains("Tenant/Added"))
                Add(e, "Tenant added", Who(e), null, "Occupied", Wpf.Ui.Controls.SymbolRegular.Person24);
            else if (e.EntityType == "Tenant")
                Add(e, "Tenant details edited", Joined(e), null, "Info", Wpf.Ui.Controls.SymbolRegular.Edit24);
            else if (e.EntityType == "Stay")
                Add(e, "Stay updated", Joined(e), null, "Info", Wpf.Ui.Controls.SymbolRegular.Edit24);

            // ----- Rooms and beds -----
            else if (e.EntityType is "Room" or "Bed")
            {
                var kind = e.EntityType;   // "Room" or "Bed"
                var title = e.Field switch
                {
                    "Added" => $"{kind} added",
                    "Activated" => $"{kind} activated",
                    "Deactivated" => $"{kind} deactivated",
                    "Maintenance started" => "Maintenance started",
                    "Maintenance ended" => "Maintenance ended",
                    "Hidden" => $"{kind} hidden",
                    "Shown again" => $"{kind} shown again",
                    _ => $"{kind} edited"
                };
                var isEdit = title.EndsWith("edited");
                var tone = e.Field switch
                {
                    "Added" => "Occupied",
                    "Deactivated" or "Hidden" => "Neutral",
                    "Maintenance started" => "Warning",
                    _ => "Info"
                };
                Add(e, title, isEdit ? e.Title + (e.Details.Count > 0 ? $" (+{e.Details.Count} more)" : "") : AfterColon(e.Title),
                    null, tone, kind == "Room" ? Wpf.Ui.Controls.SymbolRegular.Building24 : Wpf.Ui.Controls.SymbolRegular.Bed24);
            }

            // ----- Utility bills -----
            else if (e.EntityType == "UtilityBill")
            {
                var fld = e.Field;
                if (fld == "Split") Add(e, "Utility bill split", e.Title, null, "Info", Wpf.Ui.Controls.SymbolRegular.Flash24);
                else if (fld == "Split undone") Add(e, "Utility bill split undone", e.Title, null, "Info", Wpf.Ui.Controls.SymbolRegular.Flash24);
                else if (fld == "Added") Add(e, "Utility bill added", AfterColon(e.Title), null, "Occupied", Wpf.Ui.Controls.SymbolRegular.Flash24);
                else if (fld == "Deleted") Add(e, "Utility bill deleted", AfterColon(e.Title), null, "Neutral", Wpf.Ui.Controls.SymbolRegular.Flash24);
                else if (fld is "Utility type" or "Total bill" or "Due date")
                    Add(e, "Utility bill edited", Joined(e), null, "Info", Wpf.Ui.Controls.SymbolRegular.Edit24);
                else Add(e, "Utility bill updated", e.Title, null, "Info", Wpf.Ui.Controls.SymbolRegular.Flash24);
            }

            // ----- Charges -----
            else if (e.EntityType == "Charge" && e.Field.EndsWith(": generated"))
                Add(e, "Rent generated", e.Title.Replace(" rent generated:", ":"), null, "Info",
                    Wpf.Ui.Controls.SymbolRegular.Receipt24);
            else if (e.EntityType == "Charge" && e.Field.EndsWith(": voided"))
                Add(e, "Charge voided", Joined(e), null, "Warning", Wpf.Ui.Controls.SymbolRegular.Warning24);
            else if (e.EntityType == "Charge" && e.Field.EndsWith(": restored"))
                Add(e, "Charge restored", Joined(e), null, "Info", Wpf.Ui.Controls.SymbolRegular.Receipt24);
            else if (e.EntityType == "Charge" && (e.Field.EndsWith(": amount") || e.Field.EndsWith(": description")
                                                  || e.Field.EndsWith(": due date")))
                Add(e, "Charge edited", Joined(e), null, "Info", Wpf.Ui.Controls.SymbolRegular.Edit24);
            else if (e.Category == "Billing")
                Add(e, "Billing updated", Joined(e), null, "Info", Wpf.Ui.Controls.SymbolRegular.Receipt24);

            // ----- Backups -----
            else if (e.EntityType == "Backup" && e.Field == "Created")
                Add(e, "Backup created", AfterColon(e.Title), null, "Success", Wpf.Ui.Controls.SymbolRegular.Save24);

            // Receipt prints and anything else are not activity worth a dashboard row.
        }

        // Payments from before the history recorded them: all that is known is the payment date.
        var recordedIds = db.AuditLog.AsNoTracking()
            .Where(a => a.EntityType == "Payment" && a.Field == "Recorded")
            .Select(a => a.EntityId).ToHashSet();
        var cutoff = DateOnly.FromDateTime(now).AddDays(-45);
        foreach (var p in db.Payments.AsNoTracking().Include(p => p.Tenant).ToList()
                     .Where(p => !p.IsVoided && p.PaymentDate >= cutoff && !recordedIds.Contains(p.Id))
                     .OrderByDescending(p => p.Id))   // newest entered first among these
        {
            // The exact time was never stored, so rank it at the START of its day: any action with a real
            // time (moved in, moved out, a new payment...) always comes above it, never the other way round.
            var when = p.PaymentDate.ToDateTime(TimeOnly.MinValue);
            items.Add(new ActivityItem(when, false, "Payment received",
                p.Tenant.FullName + (string.IsNullOrWhiteSpace(p.Method) ? "" : $" ({p.Method})"),
                p.Amount, "Success", Wpf.Ui.Controls.SymbolRegular.Money24));
        }

        ActivityList.Children.Clear();
        var latest = items.OrderByDescending(i => i.When).Take(5).ToList();

        if (latest.Count == 0)
        {
            ActivityList.Children.Add(new TextBlock
            {
                Text = "No activity yet. Add a tenant or record a payment to get started.",
                Style = (Style)FindResource("MutedText"),
                TextWrapping = TextWrapping.Wrap
            });
            return;
        }

        foreach (var item in latest)
            ActivityList.Children.Add(MakeActivityRow(item));
    }

    private UIElement MakeActivityRow(ActivityItem item)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // The icon says what happened; its color (matching the title) says how it counts.
        var icon = new Border
        {
            Width = 34,
            Height = 34,
            CornerRadius = new CornerRadius(8),
            Margin = new Thickness(0, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Top,
            Background = Res(item.Tone + "SoftBrush"),
            Child = new Wpf.Ui.Controls.SymbolIcon(item.Icon, 18)
            {
                Foreground = Res(item.Tone + "Brush"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };

        var when = item.HasTime
            ? $"{AuditWording.DayLabel(item.When, Clock.Now)}, {AuditWording.TimeText(item.When)}"
            : Fmt.Date(DateOnly.FromDateTime(item.When));
        var note = string.IsNullOrWhiteSpace(item.Detail) ? when : $"{item.Detail}  \u00B7  {when}";

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = item.Title,
            FontWeight = FontWeights.SemiBold,
            Foreground = Res(item.Tone + "Brush")
        });
        text.Children.Add(new TextBlock
        {
            Text = note,
            Style = (Style)FindResource("MutedText"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = note
        });
        Grid.SetColumn(text, 1);

        row.Children.Add(icon);
        row.Children.Add(text);

        if (item.Amount is decimal amount)
        {
            var money = new TextBlock
            {
                Text = Fmt.Peso(amount),
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(8, 0, 0, 0),
                Foreground = Res("AppTextBrush")
            };
            Grid.SetColumn(money, 2);
            row.Children.Add(money);
        }

        return row;
    }
}
