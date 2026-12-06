using System.Windows.Threading;

namespace Nexabode.Services;

// One Windows pop-up (the corner notification), using the tray icon Windows provides for it. The icon is only there
// while the pop-up can be clicked, then it goes. Windows Forms is spelled out in full on purpose: the project does
// not import it, so its names cannot clash with WPF's.
public static class DesktopPopup
{
    private static System.Windows.Forms.NotifyIcon? _icon;
    private static Action? _done;

    // Shows the pop-up. Clicking it runs onClick. After 'seconds' (or after a click) the icon is removed and
    // whenDone runs once.
    public static void Show(string title, string text, Action onClick, int seconds, Action? whenDone = null)
    {
        Close();
        _done = whenDone;

        var icon = new System.Windows.Forms.NotifyIcon
        {
            Icon = LoadIcon(),
            Text = "Nexabode",
            Visible = true
        };
        _icon = icon;

        icon.BalloonTipClicked += (_, _) =>
        {
            try { onClick(); }
            finally { Close(); }
        };
        icon.ShowBalloonTip(10000, Limit(title, 60), Limit(text, 250), System.Windows.Forms.ToolTipIcon.None);

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Math.Max(5, seconds)) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (ReferenceEquals(_icon, icon)) Close();
        };
        timer.Start();
    }

    private static void Close()
    {
        var icon = _icon;
        _icon = null;
        if (icon != null)
        {
            try { icon.Visible = false; icon.Dispose(); } catch { }
        }

        var done = _done;
        _done = null;
        try { done?.Invoke(); } catch { }
    }

    private static string Limit(string text, int max) =>
        text.Length <= max ? text : text[..(max - 1)].TrimEnd() + "\u2026";

    private static System.Drawing.Icon LoadIcon()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe) && System.Drawing.Icon.ExtractAssociatedIcon(exe) is { } icon) return icon;
        }
        catch { /* the plain Windows icon is better than no pop-up */ }
        return System.Drawing.SystemIcons.Application;
    }
}
