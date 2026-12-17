using System.Windows;
using System.Windows.Controls;
using Accounting.Core.Services;

namespace Accounting.Wpf.Views;

public partial class SmsPanelView : UserControl
{
    public SmsPanelView()
    {
        InitializeComponent();
    }

    private void InsertComposerTokenButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag } && !string.IsNullOrEmpty(tag))
        {
            InsertAtCaret(ComposerMessageTextBox, tag);
        }
    }

    private void InsertTemplateTokenButton_Click(object sender, RoutedEventArgs e)
    {
        string? tag = null;
        if (sender is FrameworkElement fe)
        {
            tag = fe.Tag as string ?? (fe.DataContext as SmsTemplateTokenInfo)?.Tag;
        }

        if (!string.IsNullOrEmpty(tag))
        {
            InsertAtCaret(TemplateEditorTextBox, tag);
        }
    }

    private static void InsertAtCaret(TextBox textBox, string tag)
    {
        if (textBox is null) return;

        var text = textBox.Text ?? string.Empty;
        var selectionStart = textBox.SelectionLength > 0
            ? textBox.SelectionStart
            : textBox.CaretIndex;

        if (selectionStart < 0 || selectionStart > text.Length)
            selectionStart = text.Length;

        var needsLeadingSpace = selectionStart > 0 && !char.IsWhiteSpace(text[selectionStart - 1]);
        var afterIndex = selectionStart + textBox.SelectionLength;
        var needsTrailingSpace = afterIndex < text.Length && !char.IsWhiteSpace(text[afterIndex]);

        var inserted = (needsLeadingSpace ? " " : string.Empty) + tag + (needsTrailingSpace ? " " : string.Empty);

        textBox.Text = text.Remove(selectionStart, textBox.SelectionLength).Insert(selectionStart, inserted);
        textBox.CaretIndex = selectionStart + inserted.Length;
        textBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        textBox.Focus();
    }
}
