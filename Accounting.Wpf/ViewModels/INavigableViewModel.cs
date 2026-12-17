using System.Threading.Tasks;

namespace Accounting.Wpf.ViewModels;

public interface INavigableViewModel
{
    string SectionTitle { get; }
    Task LoadAsync();
    void CloseDrawer();
}
