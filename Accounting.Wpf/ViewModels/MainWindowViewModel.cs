using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Input;
using Accounting.Wpf.Mvvm;
using Accounting.Wpf.Services;

namespace Accounting.Wpf.ViewModels;

public sealed class NavigationSectionItem : ObservableObject
{
    private bool _isSelected;

    public required int Index { get; init; }
    public required string Title { get; init; }
    public required string ShortcutHint { get; init; }
    public required string IconKey { get; init; }
    public required INavigableViewModel ViewModel { get; init; }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
}

public sealed class MainWindowViewModel : ObservableObject
{
    private NavigationSectionItem _selectedSection;
    private INavigableViewModel _currentViewModel;

    public MainWindowViewModel(
        Func<Action<int>, DashboardViewModel> dashboardFactory,
        MembersAndAccountsViewModel membersVm,
        LoansAndInstallmentsViewModel loansVm,
        MembershipFeesViewModel membershipFeesVm,
        AccountingDocumentsViewModel journalVm,
        ReportsAndSettingsViewModel reportsVm,
        AccountsManagementViewModel accountsVm,
        IFundContextService fundContext,
        INotificationService notification)
    {
        Notification = notification;
        FundName = fundContext.FundName;

        var dashboardVm = dashboardFactory(NavigateToIndex);

        Sections = new List<NavigationSectionItem>
        {
            new() { Index = 0, Title = "داشبورد صندوق", ShortcutHint = "کنترل+۱", IconKey = "IconDashboard", ViewModel = dashboardVm, IsSelected = true },
            new() { Index = 1, Title = "اعضا و سپرده‌ها", ShortcutHint = "کنترل+۲", IconKey = "IconMembers", ViewModel = membersVm },
            new() { Index = 2, Title = "وام‌ها و اقساط", ShortcutHint = "کنترل+۳", IconKey = "IconLoans", ViewModel = loansVm },
            new() { Index = 3, Title = "حق عضویت اعضا", ShortcutHint = "کنترل+۴", IconKey = "IconMembershipFee", ViewModel = membershipFeesVm },
            new() { Index = 4, Title = "اسناد و دفتر کل", ShortcutHint = "کنترل+۵", IconKey = "IconJournal", ViewModel = journalVm },
            new() { Index = 5, Title = "حساب‌های واقعی و مجازی", ShortcutHint = "کنترل+۶", IconKey = "IconAccounts", ViewModel = accountsVm },
            new() { Index = 6, Title = "گزارش‌ها و تنظیمات", ShortcutHint = "کنترل+۷", IconKey = "IconReports", ViewModel = reportsVm }
        };

        _selectedSection = Sections[0];
        _currentViewModel = Sections[0].ViewModel;

        NavigateCommand = new AsyncRelayCommand(p => NavigateToAsync(Convert.ToInt32(p)), onError: ex => Notification.ShowError(ex.Message));
        RefreshActiveCommand = new AsyncRelayCommand(() => CurrentViewModel.LoadAsync(), onError: ex => Notification.ShowError(ex.Message));
        CloseActiveDrawerCommand = new RelayCommand(() => CurrentViewModel.CloseDrawer());
        DismissNotificationCommand = new RelayCommand(() => Notification.Dismiss());
    }

    public INotificationService Notification { get; }
    public string FundName { get; }
    public IReadOnlyList<NavigationSectionItem> Sections { get; }

    public ICommand NavigateCommand { get; }
    public ICommand RefreshActiveCommand { get; }
    public ICommand CloseActiveDrawerCommand { get; }
    public ICommand DismissNotificationCommand { get; }

    public INavigableViewModel CurrentViewModel
    {
        get => _currentViewModel;
        private set => SetProperty(ref _currentViewModel, value);
    }

    public NavigationSectionItem SelectedSection
    {
        get => _selectedSection;
        private set => SetProperty(ref _selectedSection, value);
    }

    public async Task InitializeAsync()
    {
        await CurrentViewModel.LoadAsync();
    }

    private void NavigateToIndex(int index)
    {
        _ = NavigateToAsync(index);
    }

    public async Task NavigateToAsync(int index)
    {
        if (index < 0 || index >= Sections.Count)
            return;

        CurrentViewModel?.CloseDrawer();

        foreach (var s in Sections)
            s.IsSelected = s.Index == index;

        SelectedSection = Sections[index];
        CurrentViewModel = SelectedSection.ViewModel;
        await CurrentViewModel.LoadAsync();
    }
}
