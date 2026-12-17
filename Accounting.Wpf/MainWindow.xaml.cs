using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Accounting.Wpf.Controls;
using Accounting.Wpf.ViewModels;

namespace Accounting.Wpf;

public partial class MainWindow : Window
{
    public MainWindow(MainWindowViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        StateChanged += MainWindow_StateChanged;
        Loaded += async (_, _) =>
        {
            MaxHeight = SystemParameters.MaximizedPrimaryScreenHeight;
            try
            {
                await viewModel.InitializeAsync();
            }
            catch (Exception ex)
            {
                App.LogException("MainWindow.Loaded", ex);
                viewModel.Notification.ShowError($"خطا در بارگذاری داشبورد: {ex.InnerException?.Message ?? ex.Message}");
            }
        };
    }

    private void MainWindow_StateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Maximized)
        {
            WindowFrameBorder.Padding = new Thickness(7);
            WindowFrameBorder.BorderThickness = new Thickness(0);
        }
        else
        {
            WindowFrameBorder.Padding = new Thickness(0);
            WindowFrameBorder.BorderThickness = new Thickness(1);
        }
    }

    private void CloseWindowButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void MinimizeWindowButton_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void MaximizeWindowButton_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm)
            return;

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F)
        {
            var filterBar = FindVisualChild<AdvancedFilterBar>(ActiveSectionHost);
            if (filterBar != null)
            {
                filterBar.FocusSearchBox();
                e.Handled = true;
            }
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.N)
        {
            switch (vm.CurrentViewModel)
            {
                case MembersAndAccountsViewModel m when m.OpenNewMemberDrawerCommand.CanExecute(null):
                    m.OpenNewMemberDrawerCommand.Execute(null);
                    e.Handled = true;
                    break;
                case LoansAndInstallmentsViewModel l when l.OpenNewLoanDrawerCommand.CanExecute(null):
                    l.OpenNewLoanDrawerCommand.Execute(null);
                    e.Handled = true;
                    break;
                case MembershipFeesViewModel mf when mf.OpenDefineFeeDrawerCommand.CanExecute(null):
                    mf.OpenDefineFeeDrawerCommand.Execute(null);
                    e.Handled = true;
                    break;
                case AccountingDocumentsViewModel a when a.OpenNewRealTxDrawerCommand.CanExecute(null):
                    a.OpenNewRealTxDrawerCommand.Execute(null);
                    e.Handled = true;
                    break;
                case AccountsManagementViewModel acc when acc.OpenNewAccountAutoCommand.CanExecute(null):
                    acc.OpenNewAccountAutoCommand.Execute(null);
                    e.Handled = true;
                    break;
            }
        }
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T typed)
                return typed;

            var nested = FindVisualChild<T>(child);
            if (nested != null)
                return nested;
        }
        return null;
    }
}
