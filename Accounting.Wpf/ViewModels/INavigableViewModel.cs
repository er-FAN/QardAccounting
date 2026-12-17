using System.Threading.Tasks;

namespace Accounting.Wpf.ViewModels;

public interface INavigableViewModel
{
    string SectionTitle { get; }
    bool IsLoading { get; }
    Task LoadAsync();
    void CloseDrawer();
}
