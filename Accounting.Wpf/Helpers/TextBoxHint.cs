using System.Windows;

namespace Accounting.Wpf.Helpers;

/// <summary>
/// Attached property providing clean Material 3 placeholder/watermark text on any WPF TextBox.
/// </summary>
public static class TextBoxHint
{
    public static readonly DependencyProperty PlaceholderProperty =
        DependencyProperty.RegisterAttached(
            "Placeholder",
            typeof(string),
            typeof(TextBoxHint),
            new FrameworkPropertyMetadata(string.Empty));

    public static string GetPlaceholder(DependencyObject obj) =>
        (string)obj.GetValue(PlaceholderProperty);

    public static void SetPlaceholder(DependencyObject obj, string value) =>
        obj.SetValue(PlaceholderProperty, value);
}
