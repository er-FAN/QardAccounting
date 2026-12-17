using System.Windows.Controls;

namespace Accounting.Wpf.Controls;

public partial class AdvancedFilterBar : UserControl
{
    public AdvancedFilterBar()
    {
        InitializeComponent();
    }

    public void FocusSearchBox()
    {
        QuickSearchBox.Focus();
        QuickSearchBox.SelectAll();
    }
}
