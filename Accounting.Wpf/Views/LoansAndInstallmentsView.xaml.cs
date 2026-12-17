using System.Windows.Controls;

namespace Accounting.Wpf.Views;

public partial class LoansAndInstallmentsView : UserControl
{
    public LoansAndInstallmentsView()
    {
        InitializeComponent();
    }

    public void FocusSearch() => FilterBarControl.FocusSearchBox();
}
