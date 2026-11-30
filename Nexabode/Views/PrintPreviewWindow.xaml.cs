using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Nexabode.Views;

// The print window. The page is shown on the left and the printer, copies and orientation are on the right, so the
// preview and the printing choices are in one place. (Windows' own print window cannot show a preview for this kind
// of document, and its preview area cannot be filled by an app, so Nexabode has its own.)
public partial class PrintPreviewWindow : Window
{
    // A4 at 96 dots per inch, used when a printer does not report its paper size.
    private const double A4Width = 793.7;
    private const double A4Height = 1122.5;

    private readonly string _title;
    private readonly string _what;
    private readonly string? _failureNote;
    private readonly Func<double, double, FlowDocument> _build;
    private LocalPrintServer? _server;
    private bool _ready;   // false while the window is being filled in, so that is not counted as a change

    public bool Printed { get; private set; }

    // The pages on screen, kept so they can be released when the preview is drawn again.
    private readonly List<DocumentPage> _pages = new();
    private double _pageWidth = A4Width;
    private double _pageHeight = A4Height;
    private double _zoom = 100;          // in percent
    private bool _autoFit = true;        // follow the window size until the user zooms by hand
    private static readonly double[] ZoomSteps = { 25, 40, 50, 60, 75, 90, 100, 125, 150, 175, 200, 250, 300 };

    public PrintPreviewWindow(string title, string what, string? failureNote,
                              Func<double, double, FlowDocument> build)
    {
        InitializeComponent();
        _title = title;
        _what = what;
        _failureNote = failureNote;
        _build = build;

        Title = "Print: " + title;
        TitleText.Text = title;

        OrientationCombo.SelectedIndex = 0;
        LoadPrinters();
        _ready = true;
        RefreshPreview();   // throws if the document cannot be built; PrintPreview.Show reports that

        Closed += (_, _) =>
        {
            _server?.Dispose();
            ReleasePages();
        };
    }

    // ---------- Printers ----------

    private void LoadPrinters()
    {
        try
        {
            _server = new LocalPrintServer();
            var queues = _server
                .GetPrintQueues(new[] { EnumeratedPrintQueueTypes.Local, EnumeratedPrintQueueTypes.Connections })
                .OrderBy(q => q.FullName, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            PrinterCombo.ItemsSource = queues;

            string? defaultName = null;
            try { defaultName = LocalPrintServer.GetDefaultPrintQueue().FullName; }
            catch { /* no default printer set */ }

            PrinterCombo.SelectedItem = queues.FirstOrDefault(q => q.FullName == defaultName) ?? queues.FirstOrDefault();
        }
        catch
        {
            PrinterCombo.ItemsSource = null;
        }

        if (PrinterCombo.SelectedItem == null)
        {
            PrinterNote.Text = "No printer was found. Install a printer, or turn on Microsoft Print to PDF in Windows, then open this window again.";
            PrintButton.IsEnabled = false;
        }
    }

    private PrintQueue? SelectedQueue => PrinterCombo.SelectedItem as PrintQueue;
    private bool Landscape => OrientationCombo.SelectedIndex == 1;

    // The printer's own settings with the copies and orientation chosen here.
    private PrintTicket MakeTicket(PrintQueue queue, int copies)
    {
        PrintTicket ticket;
        try { ticket = (queue.UserPrintTicket ?? queue.DefaultPrintTicket).Clone(); }
        catch { ticket = new PrintTicket(); }

        ticket.CopyCount = copies;
        ticket.PageOrientation = Landscape ? PageOrientation.Landscape : PageOrientation.Portrait;
        return ticket;
    }

    // A print dialog object used only for printing and for asking the printer how big its page is (it is never shown).
    private PrintDialog MakeDialog(PrintQueue? queue, int copies)
    {
        var dialog = new PrintDialog();
        if (queue == null) return dialog;

        try
        {
            dialog.PrintQueue = queue;
            dialog.PrintTicket = MakeTicket(queue, copies);
        }
        catch
        {
            // The printer would not take the settings; the page size falls back to A4 and its own settings are used.
        }
        return dialog;
    }

    // The printable page of the chosen printer, turned to match the orientation.
    private (double Width, double Height) PageSize(PrintDialog dialog)
    {
        double w = A4Width, h = A4Height;
        try
        {
            var pw = dialog.PrintableAreaWidth;
            var ph = dialog.PrintableAreaHeight;
            if (pw > 100 && ph > 100 && !double.IsInfinity(pw) && !double.IsInfinity(ph)) { w = pw; h = ph; }
        }
        catch { /* keep A4 */ }

        if (Landscape && w < h) (w, h) = (h, w);
        if (!Landscape && w > h) (w, h) = (h, w);
        return (w, h);
    }

    // ---------- Preview ----------

    private void Settings_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        ErrorText.Visibility = Visibility.Collapsed;
        try
        {
            RefreshPreview();
        }
        catch (Exception ex)
        {
            Fail($"The {_what} could not be prepared. Details: {ex.Message}");
        }
    }

    // Draws the page for the chosen printer and orientation.
    private void RefreshPreview()
    {
        var dialog = MakeDialog(SelectedQueue, 1);
        var (w, h) = PageSize(dialog);
        var document = _build(w, h);

        // Paper is white with black text, whatever theme the app is in.
        document.Background = Brushes.White;
        document.Foreground = Brushes.Black;

        PaperText.Text = $"Paper: {Math.Round(w / 96 * 25.4)} x {Math.Round(h / 96 * 25.4)} mm (the printable area of the chosen printer).";

        // Lay the document out in pages and show each one on a white sheet.
        var paginator = ((IDocumentPaginatorSource)document).DocumentPaginator;
        paginator.ComputePageCount();

        ReleasePages();
        _pageWidth = w;
        _pageHeight = h;
        for (var i = 0; i < paginator.PageCount; i++)
        {
            var page = paginator.GetPage(i);
            _pages.Add(page);
            PageStack.Children.Add(new Border
            {
                Background = Brushes.White,
                BorderBrush = Res("AppBorderBrush"),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 0, 16),
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 8, ShadowDepth = 1, Opacity = 0.25 },
                Child = new PageVisualHost(page)
            });
        }
        PagesText.Text = paginator.PageCount == 1 ? "1 page" : $"{paginator.PageCount} pages";

        if (_autoFit) Dispatcher.BeginInvoke(new Action(FitPage), System.Windows.Threading.DispatcherPriority.Loaded);
        else SetZoom(_zoom, manual: false);
    }

    private void ReleasePages()
    {
        PageStack.Children.Clear();
        foreach (var page in _pages) page.Dispose();
        _pages.Clear();
    }

    private static Brush Res(string key) => (Brush)Application.Current.FindResource(key);

    // Shows one laid-out page. (A page is a drawing, not a control, so it needs this small holder to sit in the window.)
    private sealed class PageVisualHost : FrameworkElement
    {
        private readonly Visual _visual;
        private readonly Size _size;

        public PageVisualHost(DocumentPage page)
        {
            _visual = page.Visual;
            _size = page.Size;
            AddVisualChild(_visual);
        }

        protected override int VisualChildrenCount => 1;
        protected override Visual GetVisualChild(int index) => _visual;
        protected override Size MeasureOverride(Size availableSize) => _size;
    }

    // ---------- Zoom ----------

    // 'manual' is true when the user asked for it, which stops the preview from re-fitting itself to the window.
    private void SetZoom(double percent, bool manual)
    {
        _zoom = Math.Clamp(Math.Round(percent), ZoomSteps[0], ZoomSteps[^1]);
        PageStack.LayoutTransform = new ScaleTransform(_zoom / 100, _zoom / 100);
        ZoomText.Text = $"{_zoom:0}%";
        ZoomOutButton.IsEnabled = _zoom > ZoomSteps[0];
        ZoomInButton.IsEnabled = _zoom < ZoomSteps[^1];
        if (manual) _autoFit = false;
    }

    // The room for a page: the scrolling area less its margins and a scroll bar.
    private double RoomWidth => Math.Max(50, PreviewScroll.ActualWidth - 32 - SystemParameters.VerticalScrollBarWidth);
    private double RoomHeight => Math.Max(50, PreviewScroll.ActualHeight - 32 - SystemParameters.HorizontalScrollBarHeight);

    private void FitPage()
    {
        if (PreviewScroll.ActualWidth <= 0) return;
        _autoFit = true;
        // A whole page in the window, but never blown up beyond 100%
        SetZoom(Math.Min(100, Math.Min(RoomWidth / _pageWidth, RoomHeight / _pageHeight) * 100), manual: false);
        PreviewScroll.ScrollToTop();
    }

    private void FitPage_Click(object sender, RoutedEventArgs e) => FitPage();

    private void FitWidth_Click(object sender, RoutedEventArgs e)
    {
        SetZoom(Math.Min(300, RoomWidth / _pageWidth * 100), manual: true);
    }

    private void ActualSize_Click(object sender, RoutedEventArgs e) => SetZoom(100, manual: true);

    private void ZoomIn_Click(object sender, RoutedEventArgs e) => Step(+1);

    private void ZoomOut_Click(object sender, RoutedEventArgs e) => Step(-1);

    // Moves to the next zoom level above or below the current one.
    private void Step(int direction)
    {
        var next = direction > 0
            ? ZoomSteps.FirstOrDefault(z => z > _zoom + 0.5, ZoomSteps[^1])
            : ZoomSteps.LastOrDefault(z => z < _zoom - 0.5, ZoomSteps[0]);
        SetZoom(next, manual: true);
    }

    // Ctrl + mouse wheel zooms; the wheel on its own scrolls the pages.
    private void Preview_MouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        if ((System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) == 0) return;
        Step(e.Delta > 0 ? +1 : -1);
        e.Handled = true;
    }

    // While the user has not zoomed by hand, the page follows the size of the window.
    private void PreviewScroll_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_autoFit && _ready) FitPage();
    }

    // ---------- Printing ----------

    private void Fail(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

    private void Print_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Visibility = Visibility.Collapsed;

        var queue = SelectedQueue;
        if (queue == null) { Fail("Choose a printer."); return; }
        if (!int.TryParse(CopiesBox.Text.Trim(), out var copies) || copies < 1 || copies > 99)
        {
            Fail("Enter the number of copies as a whole number from 1 to 99.");
            return;
        }

        try
        {
            var dialog = MakeDialog(queue, copies);
            var (w, h) = PageSize(dialog);

            // A fresh copy sized for the printer's paper (a document can only be shown or printed once).
            var document = _build(w, h);
            dialog.PrintDocument(((IDocumentPaginatorSource)document).DocumentPaginator, _title);
        }
        catch (Exception ex)   // a printer can fail in many ways; whatever happens, say so and stay on this window
        {
            var message = $"The {_what} could not be printed. Details: {ex.Message}";
            if (_failureNote != null) message += "\n\n" + _failureNote;
            Fail(message);
            return;
        }

        Printed = true;
        DialogResult = true;
    }
}
