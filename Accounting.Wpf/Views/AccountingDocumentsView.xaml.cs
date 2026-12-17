using System.Windows.Controls;

namespace Accounting.Wpf.Views;

public partial class AccountingDocumentsView : UserControl
{
    public AccountingDocumentsView()
    {
        InitializeComponent();
    }

    public void FocusSearch() => JournalFilterControl.FocusSearchBox();
}
