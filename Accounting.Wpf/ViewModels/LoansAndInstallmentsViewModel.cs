using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using Accounting.Core.Models;
using Accounting.Core.Models.Filtering;
using Accounting.Core.Services;
using Accounting.Wpf.Helpers;
using Accounting.Wpf.Mvvm;
using Accounting.Wpf.Services;
using Accounting.Wpf.ViewModels.Controls;

namespace Accounting.Wpf.ViewModels;

public sealed class LoansAndInstallmentsViewModel : ObservableObject, INavigableViewModel
{
    private readonly IAccountingQueryService _queryService;
    private readonly IScheduledTaskService _taskService;
    private readonly IPartyService _partyService;
    private readonly IRealAccountService _realAccountService;
    private readonly IVirtualAccountService _virtualAccountService;
    private readonly ITransactionService _transactionService;
    private readonly IVirtualTransactionService _virtualTransactionService;
    private readonly IFundContextService _fundContext;
    private readonly IReportExportService _exportService;
    private readonly INotificationService _notification;
    private readonly ISmsService _smsService;

    private SortDescriptor _currentSort = new() { FieldName = nameof(LoanOrInstallmentDto.ScheduledAtUtc), Direction = SortDirection.Ascending };
    private ScheduledTaskType? _scopeType = ScheduledTaskType.LoanInstallment;
    private LoanOrInstallmentDto? _selectedRow;
    private bool _isLoading;
    private decimal _totalExpectedSum;
    private decimal _totalSettledSum;
    private decimal _totalRemainingSum;

    // Side Drawer
    private bool _isDrawerOpen;
    private string _drawerTitle = string.Empty;
    private string? _drawerSubtitle;
    private int _drawerMode; // 0 = Inspect / Collect Installment, 1 = New Loan & Disbursement, 2 = New Standalone Task

    // New Loan form
    private AccountParty? _selectedBorrower;
    private RealAccount? _selectedSourceRealAccount;
    private VirtualAccount? _selectedSourceVirtualAccount;
    private string _loanTitle = "وام قرض‌الحسنه ضروری";
    private string _principalAmountText = "50000000";
    private string _adminFeePercentText = "0";
    private int _installmentCount = 12;
    private int _intervalDays = 30;
    private string _firstDueDatePersian = PersianDateHelper.ToPersianDate(DateTime.Now.AddMonths(1));
    private bool _usePersianMonthlySchedule = true;
    private PaymentMethodDisplay _disbursePaymentMethod = PaymentMethodDisplay.BankTransfer;
    private string _disburseTrackingCode = string.Empty;
    private string _guarantorName = string.Empty;
    private string _collateralDescription = string.Empty;
    private string _loanNotes = string.Empty;

    // Collect / Edit Task inside Drawer
    private bool _collectFromMemberSavings;
    private RealAccount? _collectRealAccount;
    private VirtualAccount? _collectMemberSavingsAccount;
    private string _collectAmountText = string.Empty;
    private string _collectDatePersian = PersianDateHelper.ToPersianDate(DateTime.Now, includeTime: true);
    private PaymentMethodDisplay _collectPaymentMethod = PaymentMethodDisplay.CardToCard;
    private string _collectTrackingCode = string.Empty;
    private string _collectDescription = string.Empty;
    private string _editTitle = string.Empty;
    private string _editDueDatePersian = string.Empty;
    private string _editExpectedAmountText = string.Empty;
    private string _editNotes = string.Empty;

    // New Standalone Task form (Mode 2)
    private ScheduledTaskType _newTaskType = ScheduledTaskType.MembershipFee;
    private TaskCreationSource _newTaskCreationSource = TaskCreationSource.ManualByAdmin;
    private PartyOptionItem? _newTaskAssignee;
    private LoanOrInstallmentDto? _newTaskParentLoan;
    private string _newTaskTitle = string.Empty;
    private string _newTaskDueDatePersian = PersianDateHelper.ToPersianDate(DateTime.Now.AddDays(7));
    private string _newTaskExpectedAmountText = string.Empty;
    private MembershipFeeType _newMembershipFeeType = MembershipFeeType.Monthly;
    private string _newMembershipPeriodYearText = string.Empty;
    private string _newMembershipPeriodMonthText = string.Empty;
    private string _newMembershipPeriodTitle = string.Empty;
    private string _newTaskNotes = string.Empty;

    public LoansAndInstallmentsViewModel(
        IAccountingQueryService queryService,
        IScheduledTaskService taskService,
        IPartyService partyService,
        IRealAccountService realAccountService,
        IVirtualAccountService virtualAccountService,
        ITransactionService transactionService,
        IVirtualTransactionService virtualTransactionService,
        IFundContextService fundContext,
        IReportExportService exportService,
        INotificationService notification,
        ISmsService smsService)
    {
        _queryService = queryService;
        _taskService = taskService;
        _partyService = partyService;
        _realAccountService = realAccountService;
        _virtualAccountService = virtualAccountService;
        _transactionService = transactionService;
        _virtualTransactionService = virtualTransactionService;
        _fundContext = fundContext;
        _exportService = exportService;
        _notification = notification;
        _smsService = smsService;

        FilterBar = new AdvancedFilterViewModel(BuildFilterColumns(), async () =>
        {
            Pagination.ResetToFirstPage();
            await LoadPageAsync();
        });
        Pagination = new PaginationViewModel(LoadPageAsync);

        RefreshCommand = new AsyncRelayCommand(LoadAsync, onError: ex => _notification.ShowError(ex.Message));
        SortCommand = new AsyncRelayCommand(p => ApplySortAsync(p as SortRequestArgs), onError: ex => _notification.ShowError(ex.Message));
        SwitchScopeCommand = new AsyncRelayCommand(p => SwitchScopeAsync(p?.ToString()), onError: ex => _notification.ShowError(ex.Message));
        MarkOverdueCommand = new AsyncRelayCommand(MarkOverdueAsync, onError: ex => _notification.ShowError(ex.Message));

        OpenNewLoanDrawerCommand = new AsyncRelayCommand(OpenNewLoanDrawerAsync, onError: ex => _notification.ShowError(ex.Message));
        OpenNewStandaloneTaskDrawerCommand = new AsyncRelayCommand(OpenNewStandaloneTaskDrawerAsync, onError: ex => _notification.ShowError(ex.Message));
        OpenInspectDrawerCommand = new AsyncRelayCommand(p => OpenInspectDrawerAsync(p as LoanOrInstallmentDto ?? SelectedRow), onError: ex => _notification.ShowError(ex.Message));
        CloseDrawerCommand = new RelayCommand(CloseDrawer);

        CreateLoanAndDisburseCommand = new AsyncRelayCommand(CreateLoanAndDisburseAsync, onError: ex => _notification.ShowError(ex.Message));
        CreateStandaloneTaskCommand = new AsyncRelayCommand(CreateStandaloneTaskAsync, onError: ex => _notification.ShowError(ex.Message));
        CollectInstallmentCommand = new AsyncRelayCommand(CollectInstallmentAsync, onError: ex => _notification.ShowError(ex.Message));
        UpdateTaskCommand = new AsyncRelayCommand(UpdateTaskAsync, onError: ex => _notification.ShowError(ex.Message));
        CancelTaskCommand = new AsyncRelayCommand(CancelTaskAsync, onError: ex => _notification.ShowError(ex.Message));

        ExportCurrentPageXlsxCommand = new AsyncRelayCommand(() => ExportAsync(allFiltered: false, isXlsx: true), onError: ex => _notification.ShowError(ex.Message));
        ExportAllFilteredXlsxCommand = new AsyncRelayCommand(() => ExportAsync(allFiltered: true, isXlsx: true), onError: ex => _notification.ShowError(ex.Message));
        ExportAllFilteredCsvCommand = new AsyncRelayCommand(() => ExportAsync(allFiltered: true, isXlsx: false), onError: ex => _notification.ShowError(ex.Message));
        PrintReportCommand = new AsyncRelayCommand(PrintFilteredAsync, onError: ex => _notification.ShowError(ex.Message));
    }

    public string SectionTitle => "مدیریت وام‌های قرض‌الحسنه و اقساط";

    public AdvancedFilterViewModel FilterBar { get; }
    public PaginationViewModel Pagination { get; }

    public ObservableCollection<LoanOrInstallmentDto> Rows { get; } = new();
    public ObservableCollection<ScheduledTask> ChildInstallments { get; } = new();
    public ObservableCollection<PartyOptionItem> Borrowers { get; } = new();
    public ObservableCollection<LoanOrInstallmentDto> ParentLoans { get; } = new();
    public ObservableCollection<RealAccount> RealAccounts { get; } = new();
    public ObservableCollection<VirtualAccount> FundVirtualPools { get; } = new();
    public ObservableCollection<VirtualAccount> BorrowerSavingsAccounts { get; } = new();
    public IReadOnlyList<PaymentMethodDisplay> PaymentMethods { get; } = Enum.GetValues<PaymentMethodDisplay>();
    public IReadOnlyList<ScheduledTaskType> StandaloneTaskTypes { get; } = new[]
    {
        ScheduledTaskType.MembershipFee,
        ScheduledTaskType.OverpaymentRefund,
        ScheduledTaskType.GeneralTask,
        ScheduledTaskType.LoanInstallment
    };
    public IReadOnlyList<TaskCreationSource> TaskCreationSources { get; } = Enum.GetValues<TaskCreationSource>();
    public IReadOnlyList<MembershipFeeType> MembershipFeeTypes { get; } = Enum.GetValues<MembershipFeeType>();

    public ICommand RefreshCommand { get; }
    public ICommand SortCommand { get; }
    public ICommand SwitchScopeCommand { get; }
    public ICommand MarkOverdueCommand { get; }
    public ICommand OpenNewLoanDrawerCommand { get; }
    public ICommand OpenNewStandaloneTaskDrawerCommand { get; }
    public ICommand OpenInspectDrawerCommand { get; }
    public ICommand CloseDrawerCommand { get; }
    public ICommand CreateLoanAndDisburseCommand { get; }
    public ICommand CreateStandaloneTaskCommand { get; }
    public ICommand CollectInstallmentCommand { get; }
    public ICommand UpdateTaskCommand { get; }
    public ICommand CancelTaskCommand { get; }
    public ICommand ExportCurrentPageXlsxCommand { get; }
    public ICommand ExportAllFilteredXlsxCommand { get; }
    public ICommand ExportAllFilteredCsvCommand { get; }
    public ICommand PrintReportCommand { get; }

    public bool IsLoading { get => _isLoading; private set => SetProperty(ref _isLoading, value); }
    public decimal TotalExpectedSum { get => _totalExpectedSum; private set => SetProperty(ref _totalExpectedSum, value); }
    public decimal TotalSettledSum { get => _totalSettledSum; private set => SetProperty(ref _totalSettledSum, value); }
    public decimal TotalRemainingSum { get => _totalRemainingSum; private set => SetProperty(ref _totalRemainingSum, value); }

    public bool IsInstallmentsScope => _scopeType == ScheduledTaskType.LoanInstallment;
    public bool IsLoansScope => _scopeType == ScheduledTaskType.LoanParent;
    public bool IsMembershipFeesScope => _scopeType == ScheduledTaskType.MembershipFee;
    public bool IsAllTasksScope => _scopeType is null;

    public LoanOrInstallmentDto? SelectedRow
    {
        get => _selectedRow;
        set => SetProperty(ref _selectedRow, value);
    }

    public bool IsDrawerOpen { get => _isDrawerOpen; set => SetProperty(ref _isDrawerOpen, value); }
    public string DrawerTitle { get => _drawerTitle; set => SetProperty(ref _drawerTitle, value); }
    public string? DrawerSubtitle { get => _drawerSubtitle; set => SetProperty(ref _drawerSubtitle, value); }
    public bool IsInspectDrawerMode => _drawerMode == 0;
    public bool IsNewLoanDrawerMode => _drawerMode == 1;
    public bool IsNewStandaloneTaskDrawerMode => _drawerMode == 2;
    public bool IsInspectingParentLoan => SelectedRow?.TaskType == ScheduledTaskType.LoanParent;
    public bool IsInspectingInstallment => SelectedRow?.TaskType == ScheduledTaskType.LoanInstallment;
    public bool IsInspectingMembershipFee => SelectedRow?.TaskType == ScheduledTaskType.MembershipFee;
    public bool IsInspectingLoanOrInstallment => SelectedRow?.LoanId.HasValue == true;
    public bool IsInspectingPayableTask => SelectedRow is not null
                                           && SelectedRow.TaskType != ScheduledTaskType.LoanParent
                                           && SelectedRow.Status is not (TaskExecutionStatus.Completed or TaskExecutionStatus.Cancelled);

    // New Loan Fields
    private PartyOptionItem? _selectedBorrowerOption;
    public PartyOptionItem? SelectedBorrowerOption { get => _selectedBorrowerOption; set => SetProperty(ref _selectedBorrowerOption, value); }
    public RealAccount? SelectedSourceRealAccount { get => _selectedSourceRealAccount; set => SetProperty(ref _selectedSourceRealAccount, value); }
    public VirtualAccount? SelectedSourceVirtualAccount { get => _selectedSourceVirtualAccount; set => SetProperty(ref _selectedSourceVirtualAccount, value); }
    public string LoanTitle { get => _loanTitle; set => SetProperty(ref _loanTitle, value); }
    public string PrincipalAmountText
    {
        get => _principalAmountText;
        set
        {
            if (SetProperty(ref _principalAmountText, value))
            {
                OnPropertyChanged(nameof(CalculatedAdminFeeAmount));
                OnPropertyChanged(nameof(CalculatedTotalRepayableAmount));
            }
        }
    }
    public string AdminFeePercentText
    {
        get => _adminFeePercentText;
        set
        {
            if (SetProperty(ref _adminFeePercentText, value))
            {
                OnPropertyChanged(nameof(CalculatedAdminFeeAmount));
                OnPropertyChanged(nameof(CalculatedTotalRepayableAmount));
            }
        }
    }
    public decimal CalculatedAdminFeeAmount
    {
        get
        {
            if (!CurrencyFormatHelper.TryParseAmount(PrincipalAmountText, out var principal) || principal <= 0m)
                return 0m;
            return TryParseDecimalFlexible(AdminFeePercentText, out var pct) && pct > 0m
                ? Math.Round(principal * pct / 100m, 0, MidpointRounding.AwayFromZero)
                : 0m;
        }
    }
    public decimal CalculatedTotalRepayableAmount
    {
        get
        {
            if (!CurrencyFormatHelper.TryParseAmount(PrincipalAmountText, out var principal) || principal <= 0m)
                return 0m;
            return principal + CalculatedAdminFeeAmount;
        }
    }
    public int InstallmentCount { get => _installmentCount; set => SetProperty(ref _installmentCount, value); }
    public int IntervalDays { get => _intervalDays; set => SetProperty(ref _intervalDays, value); }
    public string FirstDueDatePersian { get => _firstDueDatePersian; set => SetProperty(ref _firstDueDatePersian, value); }
    public bool UsePersianMonthlySchedule
    {
        get => _usePersianMonthlySchedule;
        set
        {
            if (SetProperty(ref _usePersianMonthlySchedule, value))
                OnPropertyChanged(nameof(UseFixedIntervalDays));
        }
    }
    public bool UseFixedIntervalDays => !UsePersianMonthlySchedule;
    public PaymentMethodDisplay DisbursePaymentMethod { get => _disbursePaymentMethod; set => SetProperty(ref _disbursePaymentMethod, value); }
    public string DisburseTrackingCode { get => _disburseTrackingCode; set => SetProperty(ref _disburseTrackingCode, value); }
    public string GuarantorName { get => _guarantorName; set => SetProperty(ref _guarantorName, value); }
    public string CollateralDescription { get => _collateralDescription; set => SetProperty(ref _collateralDescription, value); }
    public string LoanNotes { get => _loanNotes; set => SetProperty(ref _loanNotes, value); }

    // Collect / Edit Task Fields
    public bool CollectFromMemberSavings
    {
        get => _collectFromMemberSavings;
        set
        {
            if (SetProperty(ref _collectFromMemberSavings, value))
                OnPropertyChanged(nameof(CollectFromBank));
        }
    }
    public bool CollectFromBank
    {
        get => !CollectFromMemberSavings;
        set
        {
            if (value) CollectFromMemberSavings = false;
        }
    }
    public RealAccount? CollectRealAccount { get => _collectRealAccount; set => SetProperty(ref _collectRealAccount, value); }
    public VirtualAccount? CollectMemberSavingsAccount { get => _collectMemberSavingsAccount; set => SetProperty(ref _collectMemberSavingsAccount, value); }
    public string CollectAmountText { get => _collectAmountText; set => SetProperty(ref _collectAmountText, value); }
    public string CollectDatePersian { get => _collectDatePersian; set => SetProperty(ref _collectDatePersian, value); }
    public PaymentMethodDisplay CollectPaymentMethod { get => _collectPaymentMethod; set => SetProperty(ref _collectPaymentMethod, value); }
    public string CollectTrackingCode { get => _collectTrackingCode; set => SetProperty(ref _collectTrackingCode, value); }
    public string CollectDescription { get => _collectDescription; set => SetProperty(ref _collectDescription, value); }
    public string EditTitle { get => _editTitle; set => SetProperty(ref _editTitle, value); }
    public string EditDueDatePersian { get => _editDueDatePersian; set => SetProperty(ref _editDueDatePersian, value); }
    public string EditExpectedAmountText { get => _editExpectedAmountText; set => SetProperty(ref _editExpectedAmountText, value); }
    public string EditNotes { get => _editNotes; set => SetProperty(ref _editNotes, value); }

    // New Standalone Task Fields
    public ScheduledTaskType NewTaskType
    {
        get => _newTaskType;
        set
        {
            if (SetProperty(ref _newTaskType, value))
            {
                OnPropertyChanged(nameof(ShowParentLoanPickerForNewTask));
                OnPropertyChanged(nameof(ShowMembershipFeeFieldsForNewTask));
                OnPropertyChanged(nameof(ShowNewTaskPeriodMonth));
            }
        }
    }
    public bool ShowParentLoanPickerForNewTask => NewTaskType == ScheduledTaskType.LoanInstallment;
    public bool ShowMembershipFeeFieldsForNewTask => NewTaskType == ScheduledTaskType.MembershipFee;
    public bool ShowNewTaskPeriodMonth => NewTaskType == ScheduledTaskType.MembershipFee && NewMembershipFeeType == MembershipFeeType.Monthly;
    public TaskCreationSource NewTaskCreationSource { get => _newTaskCreationSource; set => SetProperty(ref _newTaskCreationSource, value); }
    public PartyOptionItem? NewTaskAssignee { get => _newTaskAssignee; set => SetProperty(ref _newTaskAssignee, value); }
    public LoanOrInstallmentDto? NewTaskParentLoan { get => _newTaskParentLoan; set => SetProperty(ref _newTaskParentLoan, value); }
    public string NewTaskTitle { get => _newTaskTitle; set => SetProperty(ref _newTaskTitle, value); }
    public string NewTaskDueDatePersian { get => _newTaskDueDatePersian; set => SetProperty(ref _newTaskDueDatePersian, value); }
    public string NewTaskExpectedAmountText { get => _newTaskExpectedAmountText; set => SetProperty(ref _newTaskExpectedAmountText, value); }
    public MembershipFeeType NewMembershipFeeType
    {
        get => _newMembershipFeeType;
        set
        {
            if (SetProperty(ref _newMembershipFeeType, value))
                OnPropertyChanged(nameof(ShowNewTaskPeriodMonth));
        }
    }
    public string NewMembershipPeriodYearText { get => _newMembershipPeriodYearText; set => SetProperty(ref _newMembershipPeriodYearText, value); }
    public string NewMembershipPeriodMonthText { get => _newMembershipPeriodMonthText; set => SetProperty(ref _newMembershipPeriodMonthText, value); }
    public string NewMembershipPeriodTitle { get => _newMembershipPeriodTitle; set => SetProperty(ref _newMembershipPeriodTitle, value); }
    public string NewTaskNotes { get => _newTaskNotes; set => SetProperty(ref _newTaskNotes, value); }

    public async Task LoadAsync()
    {
        await LoadLookupsAsync();
        await LoadPageAsync();
    }

    private async Task LoadLookupsAsync()
    {
        var fund = await _fundContext.GetOrCreateFundPartyAsync();
        var parties = await _partyService.SearchAsync(isActive: true);
        Borrowers.Clear();
        foreach (var p in parties.Where(x => x.Id != fund.Id))
        {
            Borrowers.Add(new PartyOptionItem(p, AccountingQueryService.ResolvePartyName(p)));
        }
        SelectedBorrowerOption ??= Borrowers.FirstOrDefault();

        var reals = await _realAccountService.SearchAsync(isActive: true);
        RealAccounts.Clear();
        foreach (var r in reals) RealAccounts.Add(r);
        SelectedSourceRealAccount ??= RealAccounts.FirstOrDefault();
        CollectRealAccount ??= RealAccounts.FirstOrDefault();

        await _virtualAccountService.GetOrCreateSingletonAsync(VirtualAccountType.FundGeneralPool);
        await _virtualAccountService.GetOrCreateSingletonAsync(VirtualAccountType.LoanInstallments);
        var virtuals = await _virtualAccountService.SearchAsync(isActive: true);
        FundVirtualPools.Clear();
        foreach (var v in virtuals.Where(v => v.OwnerPartyId == null && v.AccountType != VirtualAccountType.UnallocatedHolding))
            FundVirtualPools.Add(v);
        SelectedSourceVirtualAccount ??= FundVirtualPools.FirstOrDefault(v => v.AccountType == VirtualAccountType.FundGeneralPool)
                                          ?? FundVirtualPools.FirstOrDefault();
    }

    private async Task LoadPageAsync()
    {
        IsLoading = true;
        try
        {
            var result = await _queryService.QueryScheduledTasksAsync(BuildQueryRequest(), _scopeType);
            Rows.Clear();
            foreach (var r in result.Items) Rows.Add(r);

            Pagination.UpdateFromResult(result);
            TotalExpectedSum = result.Aggregates.GetValueOrDefault("TotalExpectedAmount", 0m);
            TotalSettledSum = result.Aggregates.GetValueOrDefault("TotalSettledAmount", 0m);
            TotalRemainingSum = result.Aggregates.GetValueOrDefault("TotalRemainingAmount", 0m);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private QueryRequest BuildQueryRequest() => new()
    {
        PageNumber = Pagination.PageNumber,
        PageSize = Pagination.PageSize,
        QuickSearch = FilterBar.QuickSearch,
        Sort = _currentSort,
        Filters = FilterBar.BuildColumnFilters()
    };

    private async Task SwitchScopeAsync(string? scope)
    {
        _scopeType = scope switch
        {
            "Installments" => ScheduledTaskType.LoanInstallment,
            "Loans" => ScheduledTaskType.LoanParent,
            "MembershipFees" => ScheduledTaskType.MembershipFee,
            _ => null
        };
        OnPropertyChanged(nameof(IsInstallmentsScope));
        OnPropertyChanged(nameof(IsLoansScope));
        OnPropertyChanged(nameof(IsMembershipFeesScope));
        OnPropertyChanged(nameof(IsAllTasksScope));

        Pagination.ResetToFirstPage();
        await LoadPageAsync();
    }

    private async Task ApplySortAsync(SortRequestArgs? args)
    {
        if (args == null) return;
        _currentSort = new SortDescriptor { FieldName = args.FieldName, Direction = args.Direction };
        Pagination.ResetToFirstPage();
        await LoadPageAsync();
    }

    private async Task MarkOverdueAsync()
    {
        var count = await _taskService.MarkOverdueTasksAsync();
        await LoadPageAsync();
        _notification.ShowSuccess(count > 0
            ? $"{count} قسط معوق شناسایی و بروزرسانی شد."
            : "قسط معوق جدیدی یافت نشد.");
    }

    private async Task OpenNewLoanDrawerAsync()
    {
        await LoadLookupsAsync();
        _drawerMode = 1;
        OnPropertyChanged(nameof(IsInspectDrawerMode));
        OnPropertyChanged(nameof(IsNewLoanDrawerMode));
        OnPropertyChanged(nameof(IsNewStandaloneTaskDrawerMode));

        InstallmentCount = _fundContext.DefaultInstallmentCount;
        AdminFeePercentText = _fundContext.DefaultAdminFeePercent.ToString("0.##", CultureInfo.InvariantCulture);
        IntervalDays = 30;
        FirstDueDatePersian = PersianDateHelper.ToPersianDate(DateTime.Now.AddMonths(1));
        DisburseTrackingCode = string.Empty;
        GuarantorName = string.Empty;
        CollateralDescription = string.Empty;
        LoanNotes = string.Empty;

        DrawerTitle = "ثبت و پرداخت وام قرض‌الحسنه جدید";
        DrawerSubtitle = "ایجاد پرونده وام، زمان‌بندی اقساط شمسی و پرداخت هم‌زمان از حساب صندوق";
        IsDrawerOpen = true;
    }

    private async Task OpenNewStandaloneTaskDrawerAsync()
    {
        await LoadLookupsAsync();
        var loans = await _queryService.ExportScheduledTasksAsync(new QueryRequest(), ScheduledTaskType.LoanParent);
        ParentLoans.Clear();
        foreach (var l in loans.Where(x => x.Status != TaskExecutionStatus.Cancelled))
            ParentLoans.Add(l);

        _drawerMode = 2;
        OnPropertyChanged(nameof(IsInspectDrawerMode));
        OnPropertyChanged(nameof(IsNewLoanDrawerMode));
        OnPropertyChanged(nameof(IsNewStandaloneTaskDrawerMode));

        var pc = new PersianCalendar();
        var nowLocal = DateTime.Now;
        NewTaskType = ScheduledTaskType.MembershipFee;
        NewTaskCreationSource = TaskCreationSource.ManualByAdmin;
        NewTaskAssignee = Borrowers.FirstOrDefault();
        NewTaskParentLoan = null;
        NewTaskTitle = string.Empty;
        NewTaskDueDatePersian = PersianDateHelper.ToPersianDate(nowLocal.AddDays(7));
        NewTaskExpectedAmountText = string.Empty;
        NewMembershipFeeType = MembershipFeeType.Monthly;
        NewMembershipPeriodYearText = pc.GetYear(nowLocal).ToString(CultureInfo.InvariantCulture);
        NewMembershipPeriodMonthText = pc.GetMonth(nowLocal).ToString(CultureInfo.InvariantCulture);
        NewMembershipPeriodTitle = string.Empty;
        NewTaskNotes = string.Empty;

        DrawerTitle = "ثبت وظیفه / حق عضویت / تعهد جدید";
        DrawerSubtitle = "ثبت وظیفه زمان‌بندی‌شده (حق عضویت، بازگشت اضافه‌پرداخت، قسط دستی یا عمومی)";
        IsDrawerOpen = true;
    }

    private async Task OpenInspectDrawerAsync(LoanOrInstallmentDto? row)
    {
        if (row == null) return;
        SelectedRow = row;
        _drawerMode = 0;
        OnPropertyChanged(nameof(IsInspectDrawerMode));
        OnPropertyChanged(nameof(IsNewLoanDrawerMode));
        OnPropertyChanged(nameof(IsNewStandaloneTaskDrawerMode));
        OnPropertyChanged(nameof(IsInspectingParentLoan));
        OnPropertyChanged(nameof(IsInspectingInstallment));
        OnPropertyChanged(nameof(IsInspectingMembershipFee));
        OnPropertyChanged(nameof(IsInspectingLoanOrInstallment));
        OnPropertyChanged(nameof(IsInspectingPayableTask));

        DrawerTitle = $"{row.TaskTypeDisplay} — {row.DocumentCode}";
        DrawerSubtitle = $"{row.Title} ({row.BorrowerName})";

        CollectAmountText = row.RemainingAmount > 0m ? row.RemainingAmount.ToString("0") : string.Empty;
        CollectDatePersian = PersianDateHelper.ToPersianDate(DateTime.Now, includeTime: true);
        CollectDescription = $"وصول {row.Title}";
        CollectTrackingCode = string.Empty;
        CollectFromMemberSavings = false;
        EditTitle = row.Title;
        EditDueDatePersian = PersianDateHelper.ToPersianDate(row.ScheduledAtUtc);
        EditExpectedAmountText = row.ExpectedAmount > 0m ? row.ExpectedAmount.ToString("0") : string.Empty;
        EditNotes = row.Notes ?? string.Empty;

        ChildInstallments.Clear();
        if (row.TaskType == ScheduledTaskType.LoanParent)
        {
            var children = await _taskService.SearchAsync(parentTaskId: row.TaskId);
            foreach (var c in children) ChildInstallments.Add(c);
        }

        BorrowerSavingsAccounts.Clear();
        var memberAccounts = await _virtualAccountService.SearchAsync(
            ownerPartyId: row.AssigneePartyId,
            isActive: true);
        foreach (var acc in memberAccounts) BorrowerSavingsAccounts.Add(acc);
        CollectMemberSavingsAccount = BorrowerSavingsAccounts.FirstOrDefault();

        IsDrawerOpen = true;
    }

    private async Task CreateLoanAndDisburseAsync()
    {
        if (SelectedBorrowerOption == null || SelectedSourceRealAccount == null || SelectedSourceVirtualAccount == null)
        {
            _notification.ShowWarning("وام‌گیرنده، حساب بانکی مبدأ و سرفصل مجازی صندوق را انتخاب کنید.");
            return;
        }

        if (!CurrencyFormatHelper.TryParseAmount(PrincipalAmountText, out var principal) || principal <= 0m)
        {
            _notification.ShowWarning("مبلغ اصل وام باید عددی مثبت باشد.");
            return;
        }

        if (!PersianDateHelper.TryParseFlexibleDateToUtc(FirstDueDatePersian, endOfDay: false, out var firstDueUtc))
        {
            _notification.ShowWarning("تاریخ سررسید قسط اول معتبر نیست (مثال: 1405/10/15).");
            return;
        }

        if (!TryParseDecimalFlexible(AdminFeePercentText, out var adminFeePercent) || adminFeePercent is < 0m or > 100m)
        {
            _notification.ShowWarning("درصد کارمزد باید عددی بین ۰ تا ۱۰۰ باشد.");
            return;
        }

        // Use noon UTC sentinel so PersianCalendar month arithmetic never shifts a day across DST/timezones
        var localDate = firstDueUtc.ToLocalTime().Date;
        var noonUtc = new DateTime(localDate.Year, localDate.Month, localDate.Day, 12, 0, 0, DateTimeKind.Utc);

        var borrowerId = SelectedBorrowerOption.Party.Id;
        var loanTitleSnapshot = LoanTitle;
        var trackingSnapshot = DisburseTrackingCode;
        var notesSnapshot = LoanNotes;

        var fund = await _fundContext.GetOrCreateFundPartyAsync();
        var (loanTask, disbursementTx) = await _transactionService.RecordLoanAndDisburseAsync(
            borrowerPartyId: borrowerId,
            fundPartyId: fund.Id,
            sourceRealAccountId: SelectedSourceRealAccount.Id,
            sourceVirtualAccountId: SelectedSourceVirtualAccount.Id,
            loanTitle: loanTitleSnapshot,
            principalAmount: principal,
            installmentCount: InstallmentCount,
            firstInstallmentDueUtc: noonUtc,
            intervalDays: Math.Clamp(IntervalDays, 1, 3650),
            usePersianMonthlySchedule: UsePersianMonthlySchedule,
            paymentMethod: DisbursePaymentMethod,
            trackingCode: trackingSnapshot,
            notes: notesSnapshot,
            adminFeePercent: adminFeePercent,
            guarantorName: GuarantorName,
            collateralDescription: CollateralDescription);

        IsDrawerOpen = false;
        await LoadAsync();
        _notification.ShowSuccess($"وام «{loanTitleSnapshot}» با {InstallmentCount} قسط ثبت و پرداخت شد.");

        _ = SendSmsSafeAsync(new SmsEventNotificationRequest
        {
            EventType = SmsEventType.LoanDisbursed,
            RecipientPartyId = borrowerId,
            FundName = _fundContext.FundName,
            Amount = principal,
            Title = loanTitleSnapshot,
            EventDateUtc = disbursementTx.OccurredAtUtc,
            DueDateUtc = noonUtc,
            TrackingCode = trackingSnapshot,
            Description = notesSnapshot,
            RelatedTransactionId = disbursementTx.Id,
            RelatedScheduledTaskId = loanTask.Id
        });
    }

    private async Task CreateStandaloneTaskAsync()
    {
        if (NewTaskAssignee == null || string.IsNullOrWhiteSpace(NewTaskTitle))
        {
            _notification.ShowWarning("شخص مسئول (عضو) و عنوان وظیفه را وارد کنید.");
            return;
        }

        if (!PersianDateHelper.TryParseFlexibleDateToUtc(NewTaskDueDatePersian, endOfDay: false, out var dueUtc))
        {
            _notification.ShowWarning("فرمت تاریخ سررسید معتبر نیست.");
            return;
        }

        decimal? expected = null;
        if (!string.IsNullOrWhiteSpace(NewTaskExpectedAmountText))
        {
            if (!CurrencyFormatHelper.TryParseAmount(NewTaskExpectedAmountText, out var parsed) || parsed <= 0m)
            {
                _notification.ShowWarning("مبلغ مورد انتظار باید عددی مثبت باشد.");
                return;
            }
            expected = parsed;
        }

        int? periodYear = null;
        if (!string.IsNullOrWhiteSpace(NewMembershipPeriodYearText))
        {
            if (!int.TryParse(NormalizeDigits(NewMembershipPeriodYearText), out var yr) || yr is < 1300 or > 2500)
            {
                _notification.ShowWarning("سال دوره حق عضویت معتبر نیست (مثال: 1405).");
                return;
            }
            periodYear = yr;
        }

        int? periodMonth = null;
        if (ShowNewTaskPeriodMonth && !string.IsNullOrWhiteSpace(NewMembershipPeriodMonthText))
        {
            if (!int.TryParse(NormalizeDigits(NewMembershipPeriodMonthText), out var mo) || mo is < 1 or > 12)
            {
                _notification.ShowWarning("ماه دوره حق عضویت باید بین ۱ تا ۱۲ باشد.");
                return;
            }
            periodMonth = mo;
        }

        var newTask = new ScheduledTask
        {
            Title = NewTaskTitle.Trim(),
            TaskType = NewTaskType,
            CreationSource = NewTaskCreationSource,
            AssigneePartyId = NewTaskAssignee.Party.Id,
            ParentTaskId = ShowParentLoanPickerForNewTask ? NewTaskParentLoan?.TaskId : null,
            ScheduledAtUtc = dueUtc,
            ExpectedAmount = expected,
            Notes = NewTaskNotes
        };

        if (NewTaskType == ScheduledTaskType.MembershipFee)
        {
            newTask.MembershipFeeDetail = new MembershipFee
            {
                FeeType = NewMembershipFeeType,
                PeriodYear = periodYear,
                PeriodMonth = periodMonth,
                PeriodTitle = string.IsNullOrWhiteSpace(NewMembershipPeriodTitle) ? null : NewMembershipPeriodTitle.Trim(),
                Amount = expected ?? 0m,
                DueDateUtc = dueUtc,
                Notes = NewTaskNotes
            };
        }

        var createdTask = await _taskService.CreateTaskAsync(newTask);

        IsDrawerOpen = false;
        await LoadAsync();
        _notification.ShowSuccess($"وظیفه «{NewTaskTitle.Trim()}» با موفقیت ثبت شد.");

        if (createdTask.TaskType == ScheduledTaskType.MembershipFee)
        {
            _ = SendSmsSafeAsync(new SmsEventNotificationRequest
            {
                EventType = SmsEventType.MembershipFeeCreated,
                RecipientPartyId = createdTask.AssigneePartyId,
                FundName = _fundContext.FundName,
                Amount = createdTask.ExpectedAmount,
                Title = createdTask.Title,
                DueDateUtc = createdTask.ScheduledAtUtc,
                Description = createdTask.Notes,
                RelatedScheduledTaskId = createdTask.Id
            });
        }
    }

    private async Task CollectInstallmentAsync()
    {
        var targetRow = SelectedRow;
        if (targetRow == null) return;
        if (!CurrencyFormatHelper.TryParseAmount(CollectAmountText, out var amount) || amount <= 0m)
        {
            _notification.ShowWarning("مبلغ وصول قسط باید بزرگ‌تر از صفر باشد.");
            return;
        }

        var targetPoolType = targetRow.TaskType == ScheduledTaskType.MembershipFee
            ? VirtualAccountType.MembershipFees
            : VirtualAccountType.LoanInstallments;
        var targetPool = await _virtualAccountService.GetOrCreateSingletonAsync(targetPoolType);
        var trackingSnapshot = CollectTrackingCode;
        var txDescription = string.IsNullOrWhiteSpace(CollectDescription)
            ? $"وصول {targetRow.Title}"
            : CollectDescription.Trim();
        var occurredUtcSnapshot = DateTime.UtcNow;
        Guid? recordedTxId = null;

        if (CollectFromMemberSavings)
        {
            if (CollectMemberSavingsAccount == null)
            {
                _notification.ShowWarning("این عضو حساب پس‌انداز فعالی برای کسر قسط ندارد.");
                return;
            }

            if (amount > targetRow.RemainingAmount)
            {
                _notification.ShowWarning($"مبلغ کسر از پس‌انداز نمی‌تواند از مانده قسط ({CurrencyFormatHelper.FormatRial(targetRow.RemainingAmount, true)}) بیشتر باشد.");
                return;
            }

            txDescription = string.IsNullOrWhiteSpace(CollectDescription)
                ? $"پرداخت {targetRow.Title} از پس‌انداز"
                : CollectDescription.Trim();

            await _virtualTransactionService.TransferAsync(
                sourceVirtualAccountId: CollectMemberSavingsAccount.Id,
                destinationVirtualAccountId: targetPool.Id,
                amount: amount,
                scheduledTaskId: targetRow.TaskId,
                description: txDescription);
        }
        else
        {
            if (CollectRealAccount == null)
            {
                _notification.ShowWarning("حساب بانکی مقصد وصول قسط را انتخاب کنید.");
                return;
            }

            if (!PersianDateHelper.TryParseFlexibleDateTimeToUtc(CollectDatePersian, out var hasExplicitTime, out var collectStartUtc))
            {
                _notification.ShowWarning("تاریخ و ساعت وصول نامعتبر است (مثال: 1405/09/26 14:30).");
                return;
            }
            var collectLocalDate = collectStartUtc.ToLocalTime().Date;
            var collectUtc = hasExplicitTime
                ? collectStartUtc
                : collectLocalDate == DateTime.Now.Date
                    ? DateTime.UtcNow
                    : DateTime.SpecifyKind(collectLocalDate.AddHours(12), DateTimeKind.Local).ToUniversalTime();
            occurredUtcSnapshot = collectUtc;

            var fund = await _fundContext.GetOrCreateFundPartyAsync();
            var tx = new Transaction
            {
                Amount = amount,
                SourcePartyId = targetRow.AssigneePartyId,
                DestinationPartyId = fund.Id,
                DestinationRealAccountId = CollectRealAccount.Id,
                PaymentMethod = CollectPaymentMethod,
                TrackingCode = trackingSnapshot,
                Description = txDescription,
                OccurredAtUtc = collectUtc
            };

            if (amount <= targetRow.RemainingAmount)
            {
                var recorded = await _transactionService.RecordInboundAndAllocateAsync(
                    tx,
                    destinationVirtualAccountId: targetPool.Id,
                    allocationAmount: amount,
                    scheduledTaskId: targetRow.TaskId,
                    allocationDescription: tx.Description);
                recordedTxId = recorded.Id;
            }
            else
            {
                // Automatic overpayment handling: settle the remaining task amount and route excess to OverpaymentRefundHolding!
                var excess = amount - targetRow.RemainingAmount;
                var recorded = await _transactionService.RecordInboundAndAllocateAsync(
                    tx,
                    destinationVirtualAccountId: targetPool.Id,
                    allocationAmount: targetRow.RemainingAmount,
                    scheduledTaskId: targetRow.TaskId,
                    allocationDescription: tx.Description);
                recordedTxId = recorded.Id;

                var overpaymentPool = await _virtualAccountService.GetOrCreateSingletonAsync(VirtualAccountType.OverpaymentRefundHolding);
                await _virtualTransactionService.AllocateAsync(
                    recorded.Id,
                    overpaymentPool.Id,
                    excess,
                    scheduledTaskId: null,
                    description: $"اضافه‌پرداخت بابت {targetRow.Title}");
            }
        }

        _notification.ShowSuccess($"وصول قسط به مبلغ {CurrencyFormatHelper.FormatRial(amount, true)} با موفقیت ثبت شد.");
        IsDrawerOpen = false;
        await LoadAsync();

        var remainingAfter = Math.Max(0m, targetRow.RemainingAmount - amount);
        _ = SendSmsSafeAsync(new SmsEventNotificationRequest
        {
            EventType = targetRow.TaskType == ScheduledTaskType.MembershipFee
                ? SmsEventType.MembershipFeeCollected
                : SmsEventType.InstallmentCollected,
            RecipientPartyId = targetRow.AssigneePartyId,
            FundName = _fundContext.FundName,
            Amount = amount,
            Balance = remainingAfter,
            Title = targetRow.Title,
            EventDateUtc = occurredUtcSnapshot,
            DueDateUtc = targetRow.ScheduledAtUtc,
            TrackingCode = trackingSnapshot,
            Description = txDescription,
            RelatedTransactionId = recordedTxId,
            RelatedScheduledTaskId = targetRow.TaskId
        });
    }

    private async Task UpdateTaskAsync()
    {
        if (SelectedRow == null) return;
        if (string.IsNullOrWhiteSpace(EditTitle))
        {
            _notification.ShowWarning("عنوان وظیفه / قسط نمی‌تواند خالی باشد.");
            return;
        }
        if (!PersianDateHelper.TryParseFlexibleDateToUtc(EditDueDatePersian, endOfDay: false, out var dueUtc))
        {
            _notification.ShowWarning("فرمت تاریخ سررسید معتبر نیست.");
            return;
        }

        decimal? expected = null;
        if (!string.IsNullOrWhiteSpace(EditExpectedAmountText))
        {
            if (!CurrencyFormatHelper.TryParseAmount(EditExpectedAmountText, out var parsed) || parsed <= 0m)
            {
                _notification.ShowWarning("مبلغ مورد انتظار نامعتبر است.");
                return;
            }
            expected = parsed;
        }

        await _taskService.UpdateTaskAsync(SelectedRow.TaskId, EditTitle.Trim(), dueUtc, expected, EditNotes);
        _notification.ShowSuccess("اطلاعات پرونده / قسط بروزرسانی شد.");
        IsDrawerOpen = false;
        await LoadPageAsync();
    }

    private async Task CancelTaskAsync()
    {
        if (SelectedRow == null) return;
        await _taskService.CancelTaskAsync(SelectedRow.TaskId, "لغو توسط اپراتور صندوق");
        _notification.ShowSuccess("پرونده / قسط با موفقیت لغو شد.");
        IsDrawerOpen = false;
        await LoadPageAsync();
    }

    private async Task ExportAsync(bool allFiltered, bool isXlsx)
    {
        var rows = allFiltered
            ? await _queryService.ExportScheduledTasksAsync(BuildQueryRequest(), _scopeType)
            : Rows.ToList();

        var scopeLabel = allFiltered ? "تمام نتایج فیلترشده از بک‌اند" : $"صفحه {Pagination.PageNumber} از {Pagination.TotalPages}";
        var ext = isXlsx ? ".xlsx" : ".csv";
        var filter = isXlsx ? "فایل اکسل (*.xlsx)|*.xlsx" : "فایل متنی فارسی (*.csv)|*.csv";
        var path = ExportDialogHelper.PromptSavePath($"گزارش_وام_و_اقساط_{DateTime.Now:yyyyMMdd_HHmm}", ext, filter);
        if (string.IsNullOrWhiteSpace(path)) return;

        var options = new ReportExportOptions("گزارش وام‌ها و اقساط صندوق", scopeLabel, FilterBar.GetActiveSummaries());
        var cols = GetExportColumns();

        if (isXlsx) _exportService.ExportXlsx(path, rows, cols, options);
        else _exportService.ExportCsv(path, rows, cols, options);

        _notification.ShowSuccess($"خروجی گزارش ذخیره شد:\n{path}");
    }

    private async Task PrintFilteredAsync()
    {
        var rows = await _queryService.ExportScheduledTasksAsync(BuildQueryRequest(), _scopeType);
        var options = new ReportExportOptions("گزارش وام‌ها و اقساط صندوق", "تمام نتایج فیلترشده از بک‌اند", FilterBar.GetActiveSummaries());
        _exportService.ShowPrintPreview(rows, GetExportColumns(), options);
    }

    private static IReadOnlyList<ExportColumn<LoanOrInstallmentDto>> GetExportColumns() => new[]
    {
        new ExportColumn<LoanOrInstallmentDto>("کد پرونده/قسط", x => x.DocumentCode),
        new ExportColumn<LoanOrInstallmentDto>("شماره پرونده وام", x => x.LoanNumber ?? "—"),
        new ExportColumn<LoanOrInstallmentDto>("عنوان", x => x.Title),
        new ExportColumn<LoanOrInstallmentDto>("پرونده والد", x => x.ParentTaskTitle ?? "—"),
        new ExportColumn<LoanOrInstallmentDto>("شماره قسط", x => x.InstallmentSequenceDisplay),
        new ExportColumn<LoanOrInstallmentDto>("نوع حق عضویت", x => x.FeeTypeDisplay ?? "—"),
        new ExportColumn<LoanOrInstallmentDto>("عنوان دوره", x => x.PeriodTitle ?? "—"),
        new ExportColumn<LoanOrInstallmentDto>("وام‌گیرنده / عضو", x => x.BorrowerName),
        new ExportColumn<LoanOrInstallmentDto>("کد / شناسه ملی", x => x.BorrowerNationalId ?? "—"),
        new ExportColumn<LoanOrInstallmentDto>("ضامن", x => x.GuarantorName ?? "—"),
        new ExportColumn<LoanOrInstallmentDto>("وثیقه / تضمین", x => x.CollateralDescription ?? "—"),
        new ExportColumn<LoanOrInstallmentDto>("نوع وظیفه", x => x.TaskTypeDisplay),
        new ExportColumn<LoanOrInstallmentDto>("منبع ایجاد", x => x.CreationSourceDisplay),
        new ExportColumn<LoanOrInstallmentDto>("پیشرفت اقساط", x => x.ProgressDisplay),
        new ExportColumn<LoanOrInstallmentDto>("سررسید", x => PersianDateHelper.ToPersianDate(x.ScheduledAtUtc)),
        new ExportColumn<LoanOrInstallmentDto>("تاریخ تکمیل / پرداخت", x => x.PaidAtUtc.HasValue ? PersianDateHelper.ToPersianDate(x.PaidAtUtc.Value) : "—"),
        new ExportColumn<LoanOrInstallmentDto>("اصل وام (ریال)", x => x.PrincipalAmount ?? 0m, IsNumeric: true, IncludeInSum: false),
        new ExportColumn<LoanOrInstallmentDto>("کارمزد (%)", x => x.AdminFeePercent ?? 0m, IsNumeric: true, IncludeInSum: false),
        new ExportColumn<LoanOrInstallmentDto>("سهم اصل قسط (ریال)", x => x.PrincipalPortion ?? 0m, IsNumeric: true, IncludeInSum: false),
        new ExportColumn<LoanOrInstallmentDto>("سهم کارمزد قسط (ریال)", x => x.FeePortion ?? 0m, IsNumeric: true, IncludeInSum: false),
        new ExportColumn<LoanOrInstallmentDto>("مبلغ تعهد (ریال)", x => x.ExpectedAmount, IsNumeric: true, IncludeInSum: true),
        new ExportColumn<LoanOrInstallmentDto>("وصول‌شده (ریال)", x => x.SettledAmount, IsNumeric: true, IncludeInSum: true),
        new ExportColumn<LoanOrInstallmentDto>("باقی‌مانده (ریال)", x => x.RemainingAmount, IsNumeric: true, IncludeInSum: true),
        new ExportColumn<LoanOrInstallmentDto>("وضعیت", x => x.StatusDisplay),
        new ExportColumn<LoanOrInstallmentDto>("توضیحات / یادداشت", x => x.Notes ?? "—")
    };

    private static IReadOnlyList<FilterColumnDefinition> BuildFilterColumns() => new[]
    {
        new FilterColumnDefinition { FieldName = nameof(LoanOrInstallmentDto.DocumentCode), DisplayLabel = "کد پرونده / قسط", DataType = FilterDataType.Text },
        new FilterColumnDefinition { FieldName = nameof(LoanOrInstallmentDto.LoanNumber), DisplayLabel = "شماره پرونده وام", DataType = FilterDataType.Text },
        new FilterColumnDefinition { FieldName = nameof(LoanOrInstallmentDto.Title), DisplayLabel = "عنوان وام / قسط", DataType = FilterDataType.Text },
        new FilterColumnDefinition { FieldName = nameof(LoanOrInstallmentDto.ParentTaskTitle), DisplayLabel = "پرونده والد", DataType = FilterDataType.Text },
        new FilterColumnDefinition { FieldName = nameof(LoanOrInstallmentDto.BorrowerName), DisplayLabel = "نام وام‌گیرنده / عضو", DataType = FilterDataType.Text },
        new FilterColumnDefinition { FieldName = nameof(LoanOrInstallmentDto.BorrowerNationalId), DisplayLabel = "کد / شناسه ملی", DataType = FilterDataType.Text },
        new FilterColumnDefinition { FieldName = nameof(LoanOrInstallmentDto.GuarantorName), DisplayLabel = "نام ضامن", DataType = FilterDataType.Text },
        new FilterColumnDefinition { FieldName = nameof(LoanOrInstallmentDto.PeriodTitle), DisplayLabel = "دوره حق عضویت", DataType = FilterDataType.Text },
        new FilterColumnDefinition
        {
            FieldName = nameof(LoanOrInstallmentDto.TaskType),
            DisplayLabel = "نوع وظیفه",
            DataType = FilterDataType.Selection,
            Choices = new[]
            {
                new FilterChoiceItem(ScheduledTaskType.LoanParent.ToString(), "پرونده وام"),
                new FilterChoiceItem(ScheduledTaskType.LoanInstallment.ToString(), "قسط وام"),
                new FilterChoiceItem(ScheduledTaskType.MembershipFee.ToString(), "حق عضویت"),
                new FilterChoiceItem(ScheduledTaskType.OverpaymentRefund.ToString(), "بازگشت اضافه‌پرداخت"),
                new FilterChoiceItem(ScheduledTaskType.GeneralTask.ToString(), "وظیفه عمومی")
            }
        },
        new FilterColumnDefinition
        {
            FieldName = nameof(LoanOrInstallmentDto.FeeType),
            DisplayLabel = "نوع حق عضویت",
            DataType = FilterDataType.Selection,
            Choices = new[]
            {
                new FilterChoiceItem(MembershipFeeType.Monthly.ToString(), "ماهانه"),
                new FilterChoiceItem(MembershipFeeType.Annual.ToString(), "سالانه"),
                new FilterChoiceItem(MembershipFeeType.Registration.ToString(), "ثبت‌نام / ورود"),
                new FilterChoiceItem(MembershipFeeType.SpecialContribution.ToString(), "مشارکت ویژه")
            }
        },
        new FilterColumnDefinition
        {
            FieldName = nameof(LoanOrInstallmentDto.CreationSource),
            DisplayLabel = "منبع ایجاد",
            DataType = FilterDataType.Selection,
            Choices = new[]
            {
                new FilterChoiceItem(TaskCreationSource.UpfrontBatch.ToString(), "تولید دسته‌ای اولیه"),
                new FilterChoiceItem(TaskCreationSource.AutoScheduled.ToString(), "زمان‌بندی خودکار"),
                new FilterChoiceItem(TaskCreationSource.ManualByAdmin.ToString(), "ثبت دستی مدیر"),
                new FilterChoiceItem(TaskCreationSource.AutoOverpaymentRule.ToString(), "قانون خودکار اضافه‌پرداخت")
            }
        },
        new FilterColumnDefinition
        {
            FieldName = nameof(LoanOrInstallmentDto.Status),
            DisplayLabel = "وضعیت",
            DataType = FilterDataType.Selection,
            Choices = new[]
            {
                new FilterChoiceItem(TaskExecutionStatus.Pending.ToString(), "در انتظار"),
                new FilterChoiceItem(TaskExecutionStatus.InProgress.ToString(), "در جریان"),
                new FilterChoiceItem(TaskExecutionStatus.Completed.ToString(), "تسویه‌شده"),
                new FilterChoiceItem(TaskExecutionStatus.Overdue.ToString(), "معوق"),
                new FilterChoiceItem(TaskExecutionStatus.Cancelled.ToString(), "لغوشده")
            }
        },
        new FilterColumnDefinition { FieldName = nameof(LoanOrInstallmentDto.ScheduledAtUtc), DisplayLabel = "تاریخ سررسید", DataType = FilterDataType.Date },
        new FilterColumnDefinition { FieldName = nameof(LoanOrInstallmentDto.CompletedAtUtc), DisplayLabel = "تاریخ تکمیل", DataType = FilterDataType.Date },
        new FilterColumnDefinition { FieldName = nameof(LoanOrInstallmentDto.PrincipalAmount), DisplayLabel = "مبلغ اصل وام (ریال)", DataType = FilterDataType.Numeric },
        new FilterColumnDefinition { FieldName = nameof(LoanOrInstallmentDto.AdminFeePercent), DisplayLabel = "درصد کارمزد", DataType = FilterDataType.Numeric },
        new FilterColumnDefinition { FieldName = nameof(LoanOrInstallmentDto.InstallmentNumber), DisplayLabel = "شماره قسط", DataType = FilterDataType.Numeric },
        new FilterColumnDefinition { FieldName = nameof(LoanOrInstallmentDto.ExpectedAmount), DisplayLabel = "مبلغ تعهد (ریال)", DataType = FilterDataType.Numeric },
        new FilterColumnDefinition { FieldName = nameof(LoanOrInstallmentDto.SettledAmount), DisplayLabel = "مبلغ وصول‌شده (ریال)", DataType = FilterDataType.Numeric },
        new FilterColumnDefinition { FieldName = nameof(LoanOrInstallmentDto.RemainingAmount), DisplayLabel = "مانده قابل وصول (ریال)", DataType = FilterDataType.Numeric },
        new FilterColumnDefinition { FieldName = nameof(LoanOrInstallmentDto.Notes), DisplayLabel = "توضیحات", DataType = FilterDataType.Text }
    };

    private static bool TryParseDecimalFlexible(string? text, out decimal result)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            result = 0m;
            return true;
        }
        var normalized = NormalizeDigits(text.Trim()).Replace(',', '.');
        return decimal.TryParse(normalized, NumberStyles.Number, CultureInfo.InvariantCulture, out result);
    }

    private static string NormalizeDigits(string value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        var chars = value.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            chars[i] = chars[i] switch
            {
                >= '۰' and <= '۹' => (char)('0' + (chars[i] - '۰')),
                >= '٠' and <= '٩' => (char)('0' + (chars[i] - '٠')),
                _ => chars[i]
            };
        }
        return new string(chars);
    }

    private async Task SendSmsSafeAsync(SmsEventNotificationRequest request)
    {
        try
        {
            await _smsService.SendEventNotificationAsync(request);
        }
        catch (Exception ex)
        {
            App.LogException($"LoansAndInstallmentsViewModel.SendSmsSafeAsync({request.EventType})", ex);
        }
    }

    public void CloseDrawer() => IsDrawerOpen = false;
}

public sealed record PartyOptionItem(AccountParty Party, string DisplayName)
{
    public override string ToString() => DisplayName;
}
