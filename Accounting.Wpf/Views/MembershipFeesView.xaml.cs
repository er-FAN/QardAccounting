using System.Windows.Controls;

namespace Accounting.Wpf.Views;

public partial class MembershipFeesView : UserControl
{
    public MembershipFeesView()
    {
        InitializeComponent();
    }

    public void FocusSearch() => FilterBarControl.FocusSearchBox();
}
