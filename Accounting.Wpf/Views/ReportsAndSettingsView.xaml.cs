using System.Windows;
using System.Windows.Controls;
using Accounting.Wpf.ViewModels;

namespace Accounting.Wpf.Views;

public partial class ReportsAndSettingsView : UserControl
{
    private ReportsAndSettingsViewModel? _subscribedVm;

    public ReportsAndSettingsView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Loaded += (_, _) =>
        {
            if (DataContext is ReportsAndSettingsViewModel vm && _subscribedVm is null)
            {
                _subscribedVm = vm;
                _subscribedVm.CredentialsUpdated += OnCredentialsUpdated;
            }
        };
        Unloaded += (_, _) => UnsubscribeVm();
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        UnsubscribeVm();
        if (e.NewValue is ReportsAndSettingsViewModel vm)
        {
            _subscribedVm = vm;
            _subscribedVm.CredentialsUpdated += OnCredentialsUpdated;
        }
    }

    private void UnsubscribeVm()
    {
        if (_subscribedVm is not null)
        {
            _subscribedVm.CredentialsUpdated -= OnCredentialsUpdated;
            _subscribedVm = null;
        }
    }

    private void OnCredentialsUpdated()
    {
        CurrentPasswordBox.Clear();
        NewPasswordBox.Clear();
        ConfirmNewPasswordBox.Clear();
    }

    private void CurrentPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is ReportsAndSettingsViewModel vm && sender is PasswordBox pb)
            vm.CurrentPassword = pb.Password;
    }

    private void NewPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is ReportsAndSettingsViewModel vm && sender is PasswordBox pb)
            vm.NewPassword = pb.Password;
    }

    private void ConfirmNewPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is ReportsAndSettingsViewModel vm && sender is PasswordBox pb)
            vm.ConfirmNewPassword = pb.Password;
    }
}
