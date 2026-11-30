using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace Nexabode.Controls;

// The small "* Required" note at the bottom of a form that has required fields.
public class RequiredNote : TextBlock
{
    public RequiredNote()
    {
        FontSize = 12;
        VerticalAlignment = VerticalAlignment.Center;
        SetResourceReference(StyleProperty, "MutedText");

        var star = new Run("*") { FontWeight = FontWeights.SemiBold };
        star.SetResourceReference(TextElement.ForegroundProperty, "DangerBrush");
        Inlines.Add(star);
        Inlines.Add(new Run(" Required"));
    }
}
