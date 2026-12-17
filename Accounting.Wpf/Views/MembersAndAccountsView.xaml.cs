using System.Windows.Controls;

namespace Accounting.Wpf.Views;

public partial class MembersAndAccountsView : UserControl
{
    public MembersAndAccountsView()
    {
        InitializeComponent();
    }

    public void FocusSearch() => FilterBarControl.FocusSearchBox();
}
