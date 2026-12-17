using System.Windows;
using System.Windows.Controls;
using Accounting.Wpf.ViewModels;

namespace Accounting.Wpf.Views;

public partial class AuthWindow : Window
{
    private readonly AuthViewModel _viewModel;

    public AuthWindow(AuthViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;

        _viewModel.Authenticated += () =>
        {
            DialogResult = true;
            Close();
        };

        Loaded += async (_, _) =>
        {
            await _viewModel.InitializeAsync();
            if (_viewModel.IsRegistrationMode)
                LegalNameBox.Focus();
            else
                LoginUsernameBox.Focus();
        };
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void RegPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (sender is PasswordBox pb)
            _viewModel.RegisterPassword = pb.Password;
    }

    private void RegConfirmPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (sender is PasswordBox pb)
            _viewModel.RegisterConfirmPassword = pb.Password;
    }

    private void LoginPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (sender is PasswordBox pb)
            _viewModel.LoginPassword = pb.Password;
    }
}
