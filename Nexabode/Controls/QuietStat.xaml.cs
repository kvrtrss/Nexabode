using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Nexabode.Controls;

public partial class QuietStat : UserControl
{
    public QuietStat() => InitializeComponent();

    public string Label
    {
        get => LabelText.Text;
        set => LabelText.Text = value;
    }

    public string Value
    {
        get => ValueText.Text;
        set => ValueText.Text = value;
    }

    public string Caption
    {
        get => CaptionText.Text;
        set => CaptionText.Text = value;
    }

    // Note color: Success, Warning, Danger, Info, Neutral, or AppSecondary (default), as on the original stat boxes.
    public string Tone
    {
        set
        {
            if (Application.Current.TryFindResource(value + "Brush") is Brush brush)
                CaptionText.Foreground = brush;
        }
    }
}
