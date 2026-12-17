using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using System.Windows.Input;
using Accounting.Core.Models;
using Accounting.Core.Models.Filtering;
using Accounting.Core.Services;
using Accounting.Wpf.Helpers;
using Accounting.Wpf.Mvvm;
using Accounting.Wpf.Services;

namespace Accounting.Wpf.ViewModels;

public sealed class DashboardViewModel : ObservableObject, INavigableViewModel
{
    private readonly IAccountingQueryService _queryService;
    private readonly IScheduledTaskService _taskService;
    private readonly INotificationService _notification;
    private readonly Action<int> _navigateToSection;

    private bool _isLoading;
    private decimal _totalRealBalance;
    private decimal _totalMemberSavings;
    private decimal _totalFundGeneralPool;
    private decimal _totalUnallocatedHolding;
    private decimal _totalLoansRemaining;
    private int _activeLoansCount;
    private int _overdueInstallmentsCount;
    private decimal _overdueInstallmentsAmount;
    private int _upcomingInstallmentsCount;
    private decimal _upcomingInstallmentsAmount;
    private int _activeMembersCount;
    private int _pendingMembershipFeesCount;
    private int _overdueMembershipFeesCount;
    private decimal _pendingMembershipFeesAmount;
    private int _todayTransactionsCount;
    private decimal _todayInboundTotal;
    private decimal _todayOutboundTotal;
    private string _todayPersianDate = PersianDateHelper.ToPersianLongDate(DateTime.Now);

    // Side Drawer
    private bool _isDrawerOpen;
    private string _drawerTitle = string.Empty;
    private string? _drawerSubtitle;
    private LoanOrInstallmentDto? _selectedUrgentInstallment;
    private JournalEntryDto? _selectedRecentTx;

    public DashboardViewModel(
        IAccountingQueryService queryService,
        IScheduledTaskService taskService,
        INotificationService notification,
        Action<int> navigateToSection)
    {
        _queryService = queryService;
        _taskService = taskService;
        _notification = notification;
        _navigateToSection = navigateToSection;

        RefreshCommand = new AsyncRelayCommand(LoadAsync, onError: ex => _notification.ShowError(ex.Message));
        MarkOverdueCommand = new AsyncRelayCommand(MarkOverdueAsync, onError: ex => _notification.ShowError(ex.Message));
        GoToMembersCommand = new RelayCommand(() => { CloseDrawer(); _navigateToSection(1); });
        GoToLoansCommand = new RelayCommand(() => { CloseDrawer(); _navigateToSection(2); });
        GoToMembershipFeesCommand = new RelayCommand(() => { CloseDrawer(); _navigateToSection(3); });
        GoToJournalCommand = new RelayCommand(() => { CloseDrawer(); _navigateToSection(4); });
        GoToAccountsCommand = new RelayCommand(() => { CloseDrawer(); _navigateToSection(5); });
        GoToReportsCommand = new RelayCommand(() => { CloseDrawer(); _navigateToSection(6); });
        InspectInstallmentCommand = new RelayCommand(p => OpenInstallmentDrawer(p as LoanOrInstallmentDto));
        InspectTransactionCommand = new RelayCommand(p => OpenTransactionDrawer(p as JournalEntryDto));
        CloseDrawerCommand = new RelayCommand(CloseDrawer);
    }

    public string SectionTitle => "داشبورد صندوق قرض‌الحسنه";
    public string TodayPersianDate => _todayPersianDate;

    public ObservableCollection<RealAccount> RealAccounts { get; } = new();
    public ObservableCollection<VirtualAccount> VirtualPools { get; } = new();
    public ObservableCollection<LoanOrInstallmentDto> UrgentInstallments { get; } = new();
    public ObservableCollection<JournalEntryDto> RecentTransactions { get; } = new();

    public ICommand RefreshCommand { get; }
    public ICommand MarkOverdueCommand { get; }
    public ICommand GoToMembersCommand { get; }
    public ICommand GoToLoansCommand { get; }
    public ICommand GoToJournalCommand { get; }
    public ICommand GoToReportsCommand { get; }
    public ICommand GoToAccountsCommand { get; }
    public ICommand GoToMembershipFeesCommand { get; }
    public ICommand InspectInstallmentCommand { get; }
    public ICommand InspectTransactionCommand { get; }
    public ICommand CloseDrawerCommand { get; }

    public bool IsLoading { get => _isLoading; private set => SetProperty(ref _isLoading, value); }
    public decimal TotalRealBalance { get => _totalRealBalance; private set => SetProperty(ref _totalRealBalance, value); }
    public decimal TotalMemberSavings { get => _totalMemberSavings; private set => SetProperty(ref _totalMemberSavings, value); }
    public decimal TotalFundGeneralPool { get => _totalFundGeneralPool; private set => SetProperty(ref _totalFundGeneralPool, value); }
    public decimal TotalUnallocatedHolding { get => _totalUnallocatedHolding; private set => SetProperty(ref _totalUnallocatedHolding, value); }
    public decimal TotalLoansRemaining { get => _totalLoansRemaining; private set => SetProperty(ref _totalLoansRemaining, value); }
    public int ActiveLoansCount { get => _activeLoansCount; private set => SetProperty(ref _activeLoansCount, value); }
    public int OverdueInstallmentsCount { get => _overdueInstallmentsCount; private set => SetProperty(ref _overdueInstallmentsCount, value); }
    public decimal OverdueInstallmentsAmount { get => _overdueInstallmentsAmount; private set => SetProperty(ref _overdueInstallmentsAmount, value); }
    public int UpcomingInstallmentsCount { get => _upcomingInstallmentsCount; private set => SetProperty(ref _upcomingInstallmentsCount, value); }
    public decimal UpcomingInstallmentsAmount { get => _upcomingInstallmentsAmount; private set => SetProperty(ref _upcomingInstallmentsAmount, value); }
    public int ActiveMembersCount { get => _activeMembersCount; private set => SetProperty(ref _activeMembersCount, value); }
    public int PendingMembershipFeesCount { get => _pendingMembershipFeesCount; private set => SetProperty(ref _pendingMembershipFeesCount, value); }
    public int OverdueMembershipFeesCount { get => _overdueMembershipFeesCount; private set => SetProperty(ref _overdueMembershipFeesCount, value); }
    public decimal PendingMembershipFeesAmount { get => _pendingMembershipFeesAmount; private set => SetProperty(ref _pendingMembershipFeesAmount, value); }
    public int TodayTransactionsCount { get => _todayTransactionsCount; private set => SetProperty(ref _todayTransactionsCount, value); }
    public decimal TodayInboundTotal { get => _todayInboundTotal; private set => SetProperty(ref _todayInboundTotal, value); }
    public decimal TodayOutboundTotal { get => _todayOutboundTotal; private set => SetProperty(ref _todayOutboundTotal, value); }
    public bool HasNoRealAccounts => RealAccounts.Count == 0;

    public bool IsDrawerOpen { get => _isDrawerOpen; set => SetProperty(ref _isDrawerOpen, value); }
    public string DrawerTitle { get => _drawerTitle; set => SetProperty(ref _drawerTitle, value); }
    public string? DrawerSubtitle { get => _drawerSubtitle; set => SetProperty(ref _drawerSubtitle, value); }

    public LoanOrInstallmentDto? SelectedUrgentInstallment
    {
        get => _selectedUrgentInstallment;
        set
        {
            if (SetProperty(ref _selectedUrgentInstallment, value) && value != null)
                OpenInstallmentDrawer(value);
        }
    }

    public JournalEntryDto? SelectedRecentTx
    {
        get => _selectedRecentTx;
        set
        {
            if (SetProperty(ref _selectedRecentTx, value) && value != null)
                OpenTransactionDrawer(value);
        }
    }

    public bool IsInstallmentDrawer => SelectedUrgentInstallment != null;
    public bool IsTransactionDrawer => SelectedRecentTx != null;

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            _todayPersianDate = PersianDateHelper.ToPersianLongDate(DateTime.Now);
            OnPropertyChanged(nameof(TodayPersianDate));

            var summary = await _queryService.GetDashboardSummaryAsync();

            TotalRealBalance = summary.TotalRealBalance;
            TotalMemberSavings = summary.TotalMemberSavings;
            TotalFundGeneralPool = summary.TotalFundGeneralPool;
            TotalUnallocatedHolding = summary.TotalUnallocatedHolding;
            TotalLoansRemaining = summary.TotalLoansRemaining;
            ActiveLoansCount = summary.ActiveLoansCount;
            OverdueInstallmentsCount = summary.OverdueInstallmentsCount;
            OverdueInstallmentsAmount = summary.OverdueInstallmentsAmount;
            UpcomingInstallmentsCount = summary.UpcomingInstallmentsCount;
            UpcomingInstallmentsAmount = summary.UpcomingInstallmentsAmount;
            ActiveMembersCount = summary.ActiveMembersCount;
            PendingMembershipFeesCount = summary.PendingMembershipFeesCount;
            OverdueMembershipFeesCount = summary.OverdueMembershipFeesCount;
            PendingMembershipFeesAmount = summary.PendingMembershipFeesAmount;
            TodayTransactionsCount = summary.TodayTransactionsCount;
            TodayInboundTotal = summary.TodayInboundTotal;
            TodayOutboundTotal = summary.TodayOutboundTotal;

            RealAccounts.Clear();
            foreach (var r in summary.RealAccounts) RealAccounts.Add(r);
            OnPropertyChanged(nameof(HasNoRealAccounts));

            VirtualPools.Clear();
            foreach (var v in summary.VirtualPools) VirtualPools.Add(v);

            UrgentInstallments.Clear();
            foreach (var u in summary.UrgentInstallments) UrgentInstallments.Add(u);

            RecentTransactions.Clear();
            foreach (var t in summary.RecentTransactions) RecentTransactions.Add(t);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task MarkOverdueAsync()
    {
        var count = await _taskService.MarkOverdueTasksAsync();
        await LoadAsync();
        _notification.ShowSuccess(count > 0
            ? $"{count} قسط سررسیدگذشته به وضعیت «معوق» بروزرسانی شد."
            : "تمام اقساط معوق پیش‌تر بروزرسانی شده‌اند.");
    }

    private void OpenInstallmentDrawer(LoanOrInstallmentDto? item)
    {
        if (item == null) return;
        _selectedRecentTx = null;
        _selectedUrgentInstallment = item;
        OnPropertyChanged(nameof(SelectedRecentTx));
        OnPropertyChanged(nameof(SelectedUrgentInstallment));
        OnPropertyChanged(nameof(IsInstallmentDrawer));
        OnPropertyChanged(nameof(IsTransactionDrawer));

        DrawerTitle = $"جزئیات قسط — {item.DocumentCode}";
        DrawerSubtitle = item.BorrowerName;
        IsDrawerOpen = true;
    }

    private void OpenTransactionDrawer(JournalEntryDto? tx)
    {
        if (tx == null) return;
        _selectedUrgentInstallment = null;
        _selectedRecentTx = tx;
        OnPropertyChanged(nameof(SelectedUrgentInstallment));
        OnPropertyChanged(nameof(SelectedRecentTx));
        OnPropertyChanged(nameof(IsInstallmentDrawer));
        OnPropertyChanged(nameof(IsTransactionDrawer));

        DrawerTitle = $"جزئیات سند — {tx.DocumentCode}";
        DrawerSubtitle = tx.DirectionDisplay;
        IsDrawerOpen = true;
    }

    public void CloseDrawer()
    {
        IsDrawerOpen = false;
        _selectedUrgentInstallment = null;
        _selectedRecentTx = null;
        OnPropertyChanged(nameof(SelectedUrgentInstallment));
        OnPropertyChanged(nameof(SelectedRecentTx));
        OnPropertyChanged(nameof(IsInstallmentDrawer));
        OnPropertyChanged(nameof(IsTransactionDrawer));
    }
}
