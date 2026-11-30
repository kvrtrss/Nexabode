using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace Nexabode.Controls;

// The label above a form field. A required field gets a red asterisk after its name. Used in every form that marks
// required fields, so they all look the same. (The input's own automation property says "required" for screen readers.)
public class FieldLabel : TextBlock
{
    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label), typeof(string), typeof(FieldLabel), new PropertyMetadata("", OnChanged));

    public static readonly DependencyProperty RequiredProperty = DependencyProperty.Register(
        nameof(Required), typeof(bool), typeof(FieldLabel), new PropertyMetadata(false, OnChanged));

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public bool Required
    {
        get => (bool)GetValue(RequiredProperty);
        set => SetValue(RequiredProperty, value);
    }

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((FieldLabel)d).Rebuild();

    private void Rebuild()
    {
        Inlines.Clear();
        Inlines.Add(new Run(Label));
        if (!Required) return;

        var star = new Run(" *") { FontWeight = FontWeights.SemiBold };
        star.SetResourceReference(TextElement.ForegroundProperty, "DangerBrush");
        Inlines.Add(star);
    }
}
