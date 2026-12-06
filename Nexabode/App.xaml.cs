using System.Windows;
using Nexabode.Data;
using Nexabode.Services;
using Nexabode.Views;

namespace Nexabode;

public partial class App : Application
{
    private Mutex? _singleInstance;
    private EventWaitHandle? _showSignal;

    // Gives every Nexabode window the app icon, so the taskbar, Alt+Tab and every dialog show it
    // instead of the generic Windows one. One place, so a new window needs nothing extra.
    private static void RegisterWindowIcon()
    {
        System.Windows.Media.ImageSource? icon = null;
        try { icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/Nexabode.ico")); }
        catch { /* no icon is better than no app */ }
        if (icon == null) return;

        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((sender, _) =>
            {
                if (sender is Window window && window.Icon == null) window.Icon = icon;
            }));
    }

    // The daily check started by Windows Task Scheduler: no window, no sign-in, no change to any data. It looks
    // for things worth a pop-up, shows one if there are any, and quits.
    private void RunNotifyCheck(bool force)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException += (_, args) =>
        {
            DesktopReminderTask.LogFailure(args.Exception);
            args.Handled = true;
            Shutdown();
        };

        try
        {
            var settings = AppSettings.Load();
            var today = DateOnly.FromDateTime(Clock.Now);
            var stamp = today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

            // The task is removed when the switch goes off, but a copy that was missed must still obey it.
            // "--force" is for testing: it ignores the switch and the once-a-day rule.
            if (!force && (!settings.DesktopRemindersOn || settings.DesktopReminderLastShown == stamp))
            {
                Shutdown();
                return;
            }

            // No data yet (or the first Owner was never made): nothing to report, and nothing may be created here.
            if (!DatabaseKeyProvider.DatabaseExists() || !AuthService.HasAnyAccount())
            {
                Shutdown();
                return;
            }

            List<Notice> notices;
            using (var db = AppDb.Create())
                notices = NotificationService.BuildForDesktop(db, today, settings.ReminderLeadDays);

            var reminder = DesktopReminderRules.Build(notices, today);
            if (reminder == null)
            {
                Shutdown();
                return;
            }

            if (!force) AppSettings.Update(s => s.DesktopReminderLastShown = stamp);

            var exe = Environment.ProcessPath;
            DesktopPopup.Show(reminder.Title, reminder.Body,
                onClick: () =>
                {
                    // Opens Nexabode, or brings the copy that is already open to the front.
                    if (!string.IsNullOrEmpty(exe))
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = true });
                },
                seconds: 60,
                whenDone: () => Shutdown());
        }
        catch (Exception ex)
        {
            DesktopReminderTask.LogFailure(ex);
            Shutdown();
        }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        if (e.Args.Contains(DesktopReminderTask.CheckArgument, StringComparer.OrdinalIgnoreCase))
        {
            RunNotifyCheck(force: e.Args.Contains("--force", StringComparer.OrdinalIgnoreCase));
            return;
        }

        RegisterWindowIcon();

        // Only one copy of Nexabode may run at a time, so two windows can't write to the same database.
        _singleInstance = new Mutex(true, @"Local\Nexabode.SingleInstance", out var isFirstCopy);
        if (!isFirstCopy)
        {
            // Ask the copy that is already running to come to the front, then quit quietly.
            try { EventWaitHandle.OpenExisting(@"Local\Nexabode.Show").Set(); } catch { }
            Shutdown();
            return;
        }

        ListenForSecondCopies();

        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show("An unexpected error occurred.\n\nDetails: " + args.Exception.Message +
                            "\n\nNexabode will keep running. If the problem continues, close and reopen Nexabode.",
                            "Nexabode", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        List<string> warnings;
        try
        {
            warnings = DbInitializer.Initialize();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Nexabode could not open its data.\n\nDetails: {ex.Message}\n\nNexabode will now close.", "Nexabode",
                MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
            return;
        }

        base.OnStartup(e);
        ThemeService.Initialize();
        ScrollForwarding.Register();   // one scroll area at a time; a table with nothing to scroll lets the page have the wheel
        WindowFit.Register();          // dialogs never run off a small screen
        GridColumnFix.Register();      // tables keep their column widths correct after a theme change or resize
        GridInteraction.Register();    // dragging over rows does not select them; details open for one selected row only
        DatePickerLock.Register();     // dates are picked from the calendar, never typed

        if (warnings.Count > 0)
            MessageBox.Show(
                "Nexabode could not turn on every data safety rule because your existing data already contains duplicate records:\n\n" +
                string.Join("\n\n", warnings.Select(w => "- " + w)) +
                "\n\nNexabode can still be used as normal. Please report this on the project's GitHub page so that it can be investigated.",
                "Nexabode", MessageBoxButton.OK, MessageBoxImage.Warning);

        DesktopReminderTask.SyncInBackground();   // keeps the daily pop-up pointed at this copy of Nexabode

        // A brand-new install has no accounts yet, so the first Owner account is created before anything else.
        if (!AuthService.HasAnyAccount())
        {
            new FirstRunSetupWindow().Show();
            return;
        }

        new LoginWindow().Show();
    }

    private void ListenForSecondCopies()
    {
        var signal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Nexabode.Show");
        _showSignal = signal;

        var listener = new Thread(() =>
        {
            while (signal.WaitOne())
                Dispatcher.BeginInvoke(new Action(BringWindowToFront));
        })
        { IsBackground = true, Name = "Nexabode single-instance listener" };
        listener.Start();
    }

    private void BringWindowToFront()
    {
        var window = this.Windows.OfType<Window>().FirstOrDefault(w => w.IsVisible);
        if (window == null) return;

        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;

        window.Activate();
        window.Topmost = true;    // a quick flip makes Windows really bring it to the front
        window.Topmost = false;
        window.Focus();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _singleInstance?.ReleaseMutex(); } catch { }
        _singleInstance?.Dispose();
        _showSignal?.Dispose();
        base.OnExit(e);
    }
}