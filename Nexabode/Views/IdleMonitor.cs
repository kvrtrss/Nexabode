using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Nexabode.Services;
using Wpf.Ui.Controls;

namespace Nexabode.Views;

// Signs the person out when Nexabode has been left untouched for the time chosen in Settings (IdleRules).
// "Touched" means a key press, a click, the mouse wheel or the mouse really moving, in any Nexabode window (dialogs too).
// One monitor lives as long as the main window; a new main window (after a theme change) starts its own.
public sealed class IdleMonitor
{
    // The minutes in force. Read from Settings when the app starts, and changed by Settings straight away.
    public static int Minutes { get; set; } = IdleRules.Normalize(AppSettings.Load().IdleTimeoutMinutes);

    private readonly Action<int> _signOut;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Stopwatch _sinceActivity = Stopwatch.StartNew();   // not the clock, so changing the PC's time cannot sign anyone out
    private IdleWarningWindow? _warning;
    private POINT _lastCursor;
    private bool _stopped;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT point);

    // 'signOut' is told how many minutes of no activity ended the session.
    public IdleMonitor(Action<int> signOut)
    {
        _signOut = signOut;
        GetCursorPos(out _lastCursor);
        InputManager.Current.PreProcessInput += OnInput;
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    public void Stop()
    {
        if (_stopped) return;
        _stopped = true;
        _timer.Stop();
        InputManager.Current.PreProcessInput -= OnInput;
        CloseWarning();
    }

    private void OnInput(object sender, PreProcessInputEventArgs e)
    {
        var input = e.StagingItem.Input;
        switch (input)
        {
            case MouseButtonEventArgs:
            case MouseWheelEventArgs:
            case KeyEventArgs:
            case TouchEventArgs:
                Touched();
                break;

            // Windows sometimes sends a mouse move when nothing was moved (a window redrawing under the pointer),
            // so a move only counts when the pointer is really somewhere else.
            case MouseEventArgs when input.RoutedEvent == Mouse.PreviewMouseMoveEvent:
                if (GetCursorPos(out var now) && (now.X != _lastCursor.X || now.Y != _lastCursor.Y))
                {
                    _lastCursor = now;
                    Touched();
                }
                break;
        }
    }

    private void Touched()
    {
        _sinceActivity.Restart();
        CloseWarning();
    }

    private void Tick()
    {
        var minutes = Minutes;
        var idle = _sinceActivity.Elapsed;

        if (IdleRules.IsExpired(idle, minutes))
        {
            Stop();
            _signOut(minutes);
            return;
        }

        if (IdleRules.WarningSecondsLeft(idle, minutes) is int left)
        {
            _warning ??= IdleWarningWindow.Open();
            _warning.SetSeconds(left);
        }
        else
        {
            CloseWarning();
        }
    }

    private void CloseWarning()
    {
        var warning = _warning;
        _warning = null;
        try { warning?.Close(); } catch { /* already closed */ }
    }
}

// The small "still there?" box shown for the last seconds before a sign-out. Any key press or mouse movement closes it
// (the monitor sees that as activity), and so does its button. It never takes the keyboard focus, so typing in a form is not disturbed.
public sealed class IdleWarningWindow : Window
{
    private readonly System.Windows.Controls.TextBlock _text = new()
    {
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 6, 0, 14)
    };

    private IdleWarningWindow()
    {
        Title = "Nexabode";
        Width = 380;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStyle = WindowStyle.None;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;
        ShowActivated = false;
        ShowInTaskbar = false;
        BorderThickness = new Thickness(1);
        SetResourceReference(BackgroundProperty, "AppSurfaceBrush");
        SetResourceReference(BorderBrushProperty, "AppBorderBrush");
        FontFamily = new System.Windows.Media.FontFamily("Segoe UI Variable Text, Segoe UI");

        var title = new System.Windows.Controls.TextBlock { Text = "Still there?", FontSize = 18, FontWeight = FontWeights.SemiBold };
        var stay = new Wpf.Ui.Controls.Button
        {
            Content = "Stay signed in",
            Appearance = ControlAppearance.Primary,
            HorizontalAlignment = HorizontalAlignment.Right,
            MinWidth = 140
        };
        stay.Click += (_, _) => { /* the click itself is the activity that closes this window */ };

        var panel = new System.Windows.Controls.StackPanel { Margin = new Thickness(24) };
        panel.Children.Add(title);
        panel.Children.Add(_text);
        panel.Children.Add(stay);
        Content = panel;
    }

    public static IdleWarningWindow Open()
    {
        var window = new IdleWarningWindow();
        window.Show();
        return window;
    }

    public void SetSeconds(int seconds) =>
        _text.Text = $"Nexabode has not been used for a while and will sign out in {Fmt.Count(seconds, "second")}. " +
                     "Move the mouse or press a key to stay signed in.";
}
