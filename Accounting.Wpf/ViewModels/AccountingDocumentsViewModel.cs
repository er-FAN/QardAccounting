using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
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

public sealed class VoucherLineItem : ObservableObject
{
    private readonly Action _onLineChanged;
    private int _rowNumber;
    private Guid? _virtualAccountId;
    private string _description = string.Empty;
    private decimal _debit;
    private decimal _credit;

    public VoucherLineItem(int rowNumber, Action onLineChanged)
    {
        _rowNumber = rowNumber;
        _onLineChanged = onLineChanged;
    }

    public int RowNumber
    {
        get => _rowNumber;
        set => SetProperty(ref _rowNumber, value);
    }

    public Guid? VirtualAccountId
    {
        get => _virtualAccountId;
        set
        {
            if (SetProperty(ref _virtualAccountId, value))
                _onLineChanged();
        }
    }

    public string Description
    {
        get => _description;
        set
        {
            if (SetProperty(ref _description, value))
                _onLineChanged();
        }
    }

    public decimal Debit
    {
        get => _debit;
        set
        {
            var safe = Math.Max(0m, value);
            if (SetProperty(ref _debit, safe))
            {
                OnPropertyChanged(nameof(HasBothSidesError));
                _onLineChanged();
            }
        }
    }

    public decimal Credit
    {
        get => _credit;
        set
        {
            var safe = Math.Max(0m, value);
            if (SetProperty(ref _credit, safe))
            {
                OnPropertyChanged(nameof(HasBothSidesError));
                _onLineChanged();
            }
        }
    }

    public bool HasBothSidesError => Debit > 0m && Credit > 0m;
}

public sealed class AccountingDocumentsViewModel : ObservableObject, INavigableViewModel
{
    private readonly IAccountingQueryService _queryService;
    private readonly ITransactionService _transactionService;
    private readonly IVirtualTransactionService _virtualTransactionService;
    private readonly IVirtualAccountService _virtualAccountService;
    private readonly IRealAccountService _realAccountService;
    private readonly IPartyService _partyService;
    private readonly IFundContextService _fundContext;
    private readonly IReportExportService _exportService;
    private readonly INotificationService _notification;
    private readonly ISmsService _smsService;

    private int _activeTabIndex; // 0 = Journal (Real Tx), 1 = Virtual Ledger, 2 = Inline Balanced Voucher Entry
    private SortDescriptor _journalSort = new() { FieldName = nameof(JournalEntryDto.OccurredAtUtc), Direction = SortDirection.Descending };
    private SortDescriptor _ledgerSort = new() { FieldName = nameof(VirtualLedgerEntryDto.OccurredAtUtc), Direction = SortDirection.Descending };
    private JournalEntryDto? _selectedJournalEntry;
    private bool _isLoading;

    private decimal _totalDebitAggregate;
    private decimal _totalCreditAggregate;
    private decimal _totalUnallocatedAggregate;
    private decimal _ledgerTotalAggregate;

    // Side Drawer (Inspect Transaction / Allocate Unallocated / Reverse / New Real Tx)
    private bool _isDrawerOpen;
    private string _drawerTitle = string.Empty;
    private string? _drawerSubtitle;
    private int _drawerMode; // 0 = Inspect & Allocate/Reverse, 1 = New Real Transaction (Inbound/Outbound/Internal)
    private string _reverseReason = string.Empty;
    private VirtualAccount? _allocateTargetAccount;
    private LoanOrInstallmentDto? _allocateTargetTask;
    private string _allocateAmountText = string.Empty;
    private string _allocateDescription = string.Empty;

    // New Real Transaction Drawer fields
    private TransactionDirection _newTxDirection = TransactionDirection.Inbound;
    private PartyOptionItem? _newTxParty;
    private RealAccount? _newTxSourceReal;
    private RealAccount? _newTxDestReal;
    private VirtualAccount? _newTxVirtualAccount;
    private LoanOrInstallmentDto? _newTxScheduledTask;
    private string _newTxAmountText = string.Empty;
    private string _newTxAllocationAmountText = string.Empty;
    private string _newTxDatePersian = PersianDateHelper.ToPersianDate(DateTime.Now, includeTime: true);
    private PaymentMethodDisplay _newTxPaymentMethod = PaymentMethodDisplay.CardToCard;
    private string _newTxTrackingCode = string.Empty;
    private string _newTxDescription = string.Empty;

    // Inline Quick-Create inside New Real Transaction Drawer
    private bool _isQuickRealAccountOpen;
    private string _quickRealTitle = string.Empty;
    private string _quickRealBankName = string.Empty;
    private string _quickRealAccountNumber = string.Empty;

    private bool _isQuickCounterpartyOpen;
    private bool _quickPartyIsIndividual = true;
    private string _quickPartyFirstName = string.Empty;
    private string _quickPartyLastName = string.Empty;
    private string _quickPartyFatherName = string.Empty;
    private string _quickPartyLegalName = string.Empty;
    private string _quickPartyTradeName = string.Empty;
    private string _quickPartyRegistrationNumber = string.Empty;
    private string _quickPartyNationalOrTaxId = string.Empty;
    private string _quickPartyPhone = string.Empty;
    private string _quickPartyEmail = string.Empty;
    private string _quickPartyAddress = string.Empty;
    private string _quickPartyBankCardOrIban = string.Empty;
    private string _quickPartyMembershipDatePersian = PersianDateHelper.ToPersianDate(DateTime.Now);
    private bool _quickPartyCreateSavings = true;

    private bool _isQuickVirtualAccountOpen;
    private string _quickVirtualTitle = string.Empty;
    private VirtualAccountTypeOption _quickVirtualType;
    private OwnerPartyOption? _quickVirtualOwner;

    // Inline Voucher Validation
    private string _voucherHeaderTitle = "سند حسابداری انتقالی بین سرفصل‌ها";
    private decimal _voucherTotalDebit;
    private decimal _voucherTotalCredit;
    private decimal _voucherDifference;
    private bool _isVoucherBalanced;
    private string? _voucherValidationError;

    public AccountingDocumentsViewModel(
        IAccountingQueryService queryService,
        ITransactionService transactionService,
        IVirtualTransactionService virtualTransactionService,
        IVirtualAccountService virtualAccountService,
        IRealAccountService realAccountService,
        IPartyService partyService,
        IFundContextService fundContext,
        IReportExportService exportService,
        INotificationService notification,
        ISmsService smsService)
    {
        _queryService = queryService;
        _transactionService = transactionService;
        _virtualTransactionService = virtualTransactionService;
        _virtualAccountService = virtualAccountService;
        _realAccountService = realAccountService;
        _partyService = partyService;
        _fundContext = fundContext;
        _exportService = exportService;
        _notification = notification;
        _smsService = smsService;

        JournalFilterBar = new AdvancedFilterViewModel(BuildJournalFilterColumns(), async () =>
        {
            JournalPagination.ResetToFirstPage();
            await LoadJournalPageAsync();
        });
        JournalPagination = new PaginationViewModel(LoadJournalPageAsync);

        LedgerFilterBar = new AdvancedFilterViewModel(BuildLedgerFilterColumns(), async () =>
        {
            LedgerPagination.ResetToFirstPage();
            await LoadLedgerPageAsync();
        });
        LedgerPagination = new PaginationViewModel(LoadLedgerPageAsync);

        RefreshCommand = new AsyncRelayCommand(LoadAsync, onError: ex => _notification.ShowError(ex.Message));
        SortJournalCommand = new AsyncRelayCommand(p => SortJournalAsync(p as SortRequestArgs), onError: ex => _notification.ShowError(ex.Message));
        SortLedgerCommand = new AsyncRelayCommand(p => SortLedgerAsync(p as SortRequestArgs), onError: ex => _notification.ShowError(ex.Message));

        InspectJournalCommand = new AsyncRelayCommand(p => OpenInspectDrawerAsync(p as JournalEntryDto ?? SelectedJournalEntry), onError: ex => _notification.ShowError(ex.Message));
        OpenNewRealTxDrawerCommand = new AsyncRelayCommand(OpenNewRealTxDrawerAsync, onError: ex => _notification.ShowError(ex.Message));
        CloseDrawerCommand = new RelayCommand(CloseDrawer);

        AllocatePendingCommand = new AsyncRelayCommand(AllocatePendingAsync, onError: ex => _notification.ShowError(ex.Message));
        ReverseTransactionCommand = new AsyncRelayCommand(ReverseTransactionAsync, onError: ex => _notification.ShowError(ex.Message));
        ReverseVirtualMovementCommand = new AsyncRelayCommand(p => ReverseVirtualMovementAsync(p as VirtualLedgerEntryDto), onError: ex => _notification.ShowError(ex.Message));
        SubmitNewRealTxCommand = new AsyncRelayCommand(SubmitNewRealTxAsync, onError: ex => _notification.ShowError(ex.Message));

        AddVoucherRowCommand = new RelayCommand(AddVoucherRow);
        RemoveVoucherRowCommand = new RelayCommand(p => RemoveVoucherRow(p as VoucherLineItem));
        PostBalancedVoucherCommand = new AsyncRelayCommand(PostBalancedVoucherAsync, () => IsVoucherBalanced && VoucherTotalDebit > 0m, ex => _notification.ShowError(ex.Message));

        ExportCurrentPageXlsxCommand = new AsyncRelayCommand(() => ExportActiveTabAsync(allFiltered: false, isXlsx: true), onError: ex => _notification.ShowError(ex.Message));
        ExportAllFilteredXlsxCommand = new AsyncRelayCommand(() => ExportActiveTabAsync(allFiltered: true, isXlsx: true), onError: ex => _notification.ShowError(ex.Message));
        ExportAllFilteredCsvCommand = new AsyncRelayCommand(() => ExportActiveTabAsync(allFiltered: true, isXlsx: false), onError: ex => _notification.ShowError(ex.Message));
        PrintReportCommand = new AsyncRelayCommand(PrintActiveTabAsync, onError: ex => _notification.ShowError(ex.Message));

        CreatableQuickVirtualTypes = new List<VirtualAccountTypeOption>
        {
            new(VirtualAccountType.Other, "سرفصل اختصاصی / سایر (سرمایه، درآمد، هزینه...)", RequiresOwner: false, AllowsOptionalOwner: true),
            new(VirtualAccountType.MemberPersonalBalance, "حساب پس‌انداز عضو (نیازمند مالک)", RequiresOwner: true, AllowsOptionalOwner: false),
            new(VirtualAccountType.PrepaymentCredit, "اعتبار پیش‌پرداخت طرف حساب (نیازمند مالک)", RequiresOwner: true, AllowsOptionalOwner: false)
        };
        _quickVirtualType = CreatableQuickVirtualTypes[0];

        ToggleQuickRealAccountCommand = new RelayCommand(() => IsQuickRealAccountOpen = !IsQuickRealAccountOpen);
        CreateQuickRealAccountCommand = new AsyncRelayCommand(CreateQuickRealAccountAsync, onError: ex => _notification.ShowError(ex.Message));
        ToggleQuickCounterpartyCommand = new RelayCommand(() => IsQuickCounterpartyOpen = !IsQuickCounterpartyOpen);
        CreateQuickCounterpartyCommand = new AsyncRelayCommand(CreateQuickCounterpartyAsync, onError: ex => _notification.ShowError(ex.Message));
        ToggleQuickVirtualAccountCommand = new RelayCommand(() => IsQuickVirtualAccountOpen = !IsQuickVirtualAccountOpen);
        CreateQuickVirtualAccountCommand = new AsyncRelayCommand(CreateQuickVirtualAccountAsync, onError: ex => _notification.ShowError(ex.Message));

        InitializeDefaultVoucherRows();
    }

    public string SectionTitle => "اسناد حسابداری و دفتر کل";

    public AdvancedFilterViewModel JournalFilterBar { get; }
    public PaginationViewModel JournalPagination { get; }
    public AdvancedFilterViewModel LedgerFilterBar { get; }
    public PaginationViewModel LedgerPagination { get; }

    public ObservableCollection<JournalEntryDto> JournalEntries { get; } = new();
    public ObservableCollection<VirtualLedgerEntryDto> VirtualLedgerEntries { get; } = new();
    public ObservableCollection<VirtualTransaction> InspectedVirtualMovements { get; } = new();
    public ObservableCollection<VirtualAccount> AllVirtualAccounts { get; } = new();
    public ObservableCollection<RealAccount> ActiveRealAccounts { get; } = new();
    public ObservableCollection<PartyOptionItem> Counterparties { get; } = new();
    public ObservableCollection<LoanOrInstallmentDto> OpenScheduledTasks { get; } = new();
    public ObservableCollection<VoucherLineItem> VoucherLines { get; } = new();
    public ObservableCollection<OwnerPartyOption> QuickVirtualOwners { get; } = new();
    public IReadOnlyList<VirtualAccountTypeOption> CreatableQuickVirtualTypes { get; }

    public IReadOnlyList<PaymentMethodDisplay> PaymentMethods { get; } = Enum.GetValues<PaymentMethodDisplay>();
    public IReadOnlyList<TransactionDirection> Directions { get; } = Enum.GetValues<TransactionDirection>();

    public ICommand RefreshCommand { get; }
    public ICommand SortJournalCommand { get; }
    public ICommand SortLedgerCommand { get; }
    public ICommand InspectJournalCommand { get; }
    public ICommand OpenNewRealTxDrawerCommand { get; }
    public ICommand CloseDrawerCommand { get; }
    public ICommand AllocatePendingCommand { get; }
    public ICommand ReverseTransactionCommand { get; }
    public ICommand ReverseVirtualMovementCommand { get; }
    public ICommand SubmitNewRealTxCommand { get; }
    public ICommand ToggleQuickRealAccountCommand { get; }
    public ICommand CreateQuickRealAccountCommand { get; }
    public ICommand ToggleQuickCounterpartyCommand { get; }
    public ICommand CreateQuickCounterpartyCommand { get; }
    public ICommand ToggleQuickVirtualAccountCommand { get; }
    public ICommand CreateQuickVirtualAccountCommand { get; }
    public ICommand AddVoucherRowCommand { get; }
    public ICommand RemoveVoucherRowCommand { get; }
    public ICommand PostBalancedVoucherCommand { get; }
    public ICommand ExportCurrentPageXlsxCommand { get; }
    public ICommand ExportAllFilteredXlsxCommand { get; }
    public ICommand ExportAllFilteredCsvCommand { get; }
    public ICommand PrintReportCommand { get; }

    public int ActiveTabIndex
    {
        get => _activeTabIndex;
        set => SetProperty(ref _activeTabIndex, value);
    }

    public bool IsLoading { get => _isLoading; private set => SetProperty(ref _isLoading, value); }
    public decimal TotalDebitAggregate { get => _totalDebitAggregate; private set => SetProperty(ref _totalDebitAggregate, value); }
    public decimal TotalCreditAggregate { get => _totalCreditAggregate; private set => SetProperty(ref _totalCreditAggregate, value); }
    public decimal TotalUnallocatedAggregate { get => _totalUnallocatedAggregate; private set => SetProperty(ref _totalUnallocatedAggregate, value); }
    public decimal LedgerTotalAggregate { get => _ledgerTotalAggregate; private set => SetProperty(ref _ledgerTotalAggregate, value); }

    public JournalEntryDto? SelectedJournalEntry
    {
        get => _selectedJournalEntry;
        set => SetProperty(ref _selectedJournalEntry, value);
    }

    public bool IsDrawerOpen { get => _isDrawerOpen; set => SetProperty(ref _isDrawerOpen, value); }
    public string DrawerTitle { get => _drawerTitle; set => SetProperty(ref _drawerTitle, value); }
    public string? DrawerSubtitle { get => _drawerSubtitle; set => SetProperty(ref _drawerSubtitle, value); }
    public bool IsInspectMode => _drawerMode == 0;
    public bool IsNewRealTxMode => _drawerMode == 1;
    public bool CanAllocateSelected => SelectedJournalEntry is { UnallocatedAmount: > 0m, Status: TransactionStatus.Posted };
    public bool CanReverseSelected => SelectedJournalEntry is { Status: TransactionStatus.Posted, ReversedTransactionId: null };

    public string ReverseReason { get => _reverseReason; set => SetProperty(ref _reverseReason, value); }
    public VirtualAccount? AllocateTargetAccount { get => _allocateTargetAccount; set => SetProperty(ref _allocateTargetAccount, value); }
    public LoanOrInstallmentDto? AllocateTargetTask { get => _allocateTargetTask; set => SetProperty(ref _allocateTargetTask, value); }
    public string AllocateAmountText { get => _allocateAmountText; set => SetProperty(ref _allocateAmountText, value); }
    public string AllocateDescription { get => _allocateDescription; set => SetProperty(ref _allocateDescription, value); }

    // New Real Transaction
    public TransactionDirection NewTxDirection
    {
        get => _newTxDirection;
        set
        {
            if (SetProperty(ref _newTxDirection, value))
            {
                OnPropertyChanged(nameof(RequiresSourceReal));
                OnPropertyChanged(nameof(RequiresDestReal));
                OnPropertyChanged(nameof(RequiresCounterparty));
                OnPropertyChanged(nameof(RequiresSourceVirtual));
                OnPropertyChanged(nameof(IsInboundDirection));
            }
        }
    }

    public bool RequiresSourceReal => NewTxDirection is TransactionDirection.Outbound or TransactionDirection.InternalRealTransfer;
    public bool RequiresDestReal => NewTxDirection is TransactionDirection.Inbound or TransactionDirection.InternalRealTransfer;
    public bool RequiresCounterparty => NewTxDirection != TransactionDirection.InternalRealTransfer;
    public bool RequiresSourceVirtual => NewTxDirection == TransactionDirection.Outbound;
    public bool IsInboundDirection => NewTxDirection == TransactionDirection.Inbound;

    public PartyOptionItem? NewTxParty { get => _newTxParty; set => SetProperty(ref _newTxParty, value); }
    public RealAccount? NewTxSourceReal { get => _newTxSourceReal; set => SetProperty(ref _newTxSourceReal, value); }
    public RealAccount? NewTxDestReal { get => _newTxDestReal; set => SetProperty(ref _newTxDestReal, value); }
    public VirtualAccount? NewTxVirtualAccount { get => _newTxVirtualAccount; set => SetProperty(ref _newTxVirtualAccount, value); }
    public LoanOrInstallmentDto? NewTxScheduledTask { get => _newTxScheduledTask; set => SetProperty(ref _newTxScheduledTask, value); }
    public string NewTxAmountText { get => _newTxAmountText; set => SetProperty(ref _newTxAmountText, value); }
    public string NewTxAllocationAmountText { get => _newTxAllocationAmountText; set => SetProperty(ref _newTxAllocationAmountText, value); }
    public string NewTxDatePersian { get => _newTxDatePersian; set => SetProperty(ref _newTxDatePersian, value); }
    public PaymentMethodDisplay NewTxPaymentMethod { get => _newTxPaymentMethod; set => SetProperty(ref _newTxPaymentMethod, value); }
    public string NewTxTrackingCode { get => _newTxTrackingCode; set => SetProperty(ref _newTxTrackingCode, value); }
    public string NewTxDescription { get => _newTxDescription; set => SetProperty(ref _newTxDescription, value); }

    public bool HasNoRealAccounts => ActiveRealAccounts.Count == 0;
    public bool HasNoCounterparties => Counterparties.Count == 0;

    public bool IsQuickRealAccountOpen { get => _isQuickRealAccountOpen; set => SetProperty(ref _isQuickRealAccountOpen, value); }
    public string QuickRealTitle { get => _quickRealTitle; set => SetProperty(ref _quickRealTitle, value); }
    public string QuickRealBankName { get => _quickRealBankName; set => SetProperty(ref _quickRealBankName, value); }
    public string QuickRealAccountNumber { get => _quickRealAccountNumber; set => SetProperty(ref _quickRealAccountNumber, value); }

    public bool IsQuickCounterpartyOpen { get => _isQuickCounterpartyOpen; set => SetProperty(ref _isQuickCounterpartyOpen, value); }
    public bool QuickPartyIsIndividual
    {
        get => _quickPartyIsIndividual;
        set
        {
            if (SetProperty(ref _quickPartyIsIndividual, value))
                OnPropertyChanged(nameof(QuickPartyIsOrganization));
        }
    }
    public bool QuickPartyIsOrganization
    {
        get => !QuickPartyIsIndividual;
        set
        {
            if (value) QuickPartyIsIndividual = false;
        }
    }
    public string QuickPartyFirstName { get => _quickPartyFirstName; set => SetProperty(ref _quickPartyFirstName, value); }
    public string QuickPartyLastName { get => _quickPartyLastName; set => SetProperty(ref _quickPartyLastName, value); }
    public string QuickPartyFatherName { get => _quickPartyFatherName; set => SetProperty(ref _quickPartyFatherName, value); }
    public string QuickPartyLegalName { get => _quickPartyLegalName; set => SetProperty(ref _quickPartyLegalName, value); }
    public string QuickPartyTradeName { get => _quickPartyTradeName; set => SetProperty(ref _quickPartyTradeName, value); }
    public string QuickPartyRegistrationNumber { get => _quickPartyRegistrationNumber; set => SetProperty(ref _quickPartyRegistrationNumber, value); }
    public string QuickPartyNationalOrTaxId { get => _quickPartyNationalOrTaxId; set => SetProperty(ref _quickPartyNationalOrTaxId, value); }
    public string QuickPartyPhone { get => _quickPartyPhone; set => SetProperty(ref _quickPartyPhone, value); }
    public string QuickPartyEmail { get => _quickPartyEmail; set => SetProperty(ref _quickPartyEmail, value); }
    public string QuickPartyAddress { get => _quickPartyAddress; set => SetProperty(ref _quickPartyAddress, value); }
    public string QuickPartyBankCardOrIban { get => _quickPartyBankCardOrIban; set => SetProperty(ref _quickPartyBankCardOrIban, value); }
    public string QuickPartyMembershipDatePersian { get => _quickPartyMembershipDatePersian; set => SetProperty(ref _quickPartyMembershipDatePersian, value); }
    public bool QuickPartyCreateSavings { get => _quickPartyCreateSavings; set => SetProperty(ref _quickPartyCreateSavings, value); }

    public bool IsQuickVirtualAccountOpen { get => _isQuickVirtualAccountOpen; set => SetProperty(ref _isQuickVirtualAccountOpen, value); }
    public string QuickVirtualTitle { get => _quickVirtualTitle; set => SetProperty(ref _quickVirtualTitle, value); }
    public VirtualAccountTypeOption QuickVirtualType
    {
        get => _quickVirtualType;
        set
        {
            if (SetProperty(ref _quickVirtualType, value))
            {
                OnPropertyChanged(nameof(QuickVirtualRequiresOwner));
                if (value.RequiresOwner && (QuickVirtualOwner is null || QuickVirtualOwner.PartyId is null))
                    QuickVirtualOwner = QuickVirtualOwners.FirstOrDefault(o => o.PartyId.HasValue);
            }
        }
    }
    public bool QuickVirtualRequiresOwner => QuickVirtualType.RequiresOwner;
    public OwnerPartyOption? QuickVirtualOwner { get => _quickVirtualOwner; set => SetProperty(ref _quickVirtualOwner, value); }

    // Inline Voucher Properties
    public string VoucherHeaderTitle { get => _voucherHeaderTitle; set => SetProperty(ref _voucherHeaderTitle, value); }
    public decimal VoucherTotalDebit { get => _voucherTotalDebit; private set => SetProperty(ref _voucherTotalDebit, value); }
    public decimal VoucherTotalCredit { get => _voucherTotalCredit; private set => SetProperty(ref _voucherTotalCredit, value); }
    public decimal VoucherDifference { get => _voucherDifference; private set => SetProperty(ref _voucherDifference, value); }
    public bool IsVoucherBalanced { get => _isVoucherBalanced; private set => SetProperty(ref _isVoucherBalanced, value); }
    public string? VoucherValidationError { get => _voucherValidationError; private set => SetProperty(ref _voucherValidationError, value); }

    public async Task LoadAsync()
    {
        await LoadLookupsAsync();
        await LoadJournalPageAsync();
        await LoadLedgerPageAsync();
    }

    private async Task LoadLookupsAsync()
    {
        var fund = await _fundContext.GetOrCreateFundPartyAsync();
        var parties = await _partyService.SearchAsync(isActive: true);
        Counterparties.Clear();
        QuickVirtualOwners.Clear();
        QuickVirtualOwners.Add(new OwnerPartyOption(null, "بدون مالک (حساب عمومی صندوق)"));
        foreach (var p in parties)
        {
            var resolved = AccountingQueryService.ResolvePartyName(p);
            QuickVirtualOwners.Add(new OwnerPartyOption(p.Id, resolved));
            if (p.Id != fund.Id)
                Counterparties.Add(new PartyOptionItem(p, resolved));
        }
        NewTxParty ??= Counterparties.FirstOrDefault();
        QuickVirtualOwner ??= QuickVirtualOwners.FirstOrDefault();
        OnPropertyChanged(nameof(HasNoCounterparties));

        var reals = await _realAccountService.SearchAsync(isActive: true);
        ActiveRealAccounts.Clear();
        foreach (var r in reals) ActiveRealAccounts.Add(r);
        NewTxSourceReal ??= ActiveRealAccounts.FirstOrDefault();
        NewTxDestReal ??= ActiveRealAccounts.FirstOrDefault();
        OnPropertyChanged(nameof(HasNoRealAccounts));

        var virtuals = await _virtualAccountService.SearchAsync(isActive: true);
        AllVirtualAccounts.Clear();
        foreach (var v in virtuals) AllVirtualAccounts.Add(v);
        AllocateTargetAccount ??= AllVirtualAccounts.FirstOrDefault(v => v.AccountType != VirtualAccountType.UnallocatedHolding);
        NewTxVirtualAccount ??= AllVirtualAccounts.FirstOrDefault(v => v.AccountType == VirtualAccountType.FundGeneralPool)
                                 ?? AllVirtualAccounts.FirstOrDefault();

        var tasks = await _queryService.ExportScheduledTasksAsync(new QueryRequest());
        OpenScheduledTasks.Clear();
        foreach (var t in tasks.Where(t => t.TaskType != ScheduledTaskType.LoanParent
                                           && t.Status is not (TaskExecutionStatus.Completed or TaskExecutionStatus.Cancelled)))
        {
            OpenScheduledTasks.Add(t);
        }
    }

    private async Task LoadJournalPageAsync()
    {
        IsLoading = true;
        try
        {
            var result = await _queryService.QueryJournalEntriesAsync(BuildJournalRequest());
            JournalEntries.Clear();
            foreach (var item in result.Items) JournalEntries.Add(item);

            JournalPagination.UpdateFromResult(result);
            TotalDebitAggregate = result.Aggregates.GetValueOrDefault("TotalDebit", 0m);
            TotalCreditAggregate = result.Aggregates.GetValueOrDefault("TotalCredit", 0m);
            TotalUnallocatedAggregate = result.Aggregates.GetValueOrDefault("TotalUnallocated", 0m);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task LoadLedgerPageAsync()
    {
        var result = await _queryService.QueryVirtualLedgerAsync(BuildLedgerRequest());
        VirtualLedgerEntries.Clear();
        foreach (var item in result.Items) VirtualLedgerEntries.Add(item);

        LedgerPagination.UpdateFromResult(result);
        LedgerTotalAggregate = result.Aggregates.GetValueOrDefault("TotalAmount", 0m);
    }

    private QueryRequest BuildJournalRequest() => new()
    {
        PageNumber = JournalPagination.PageNumber,
        PageSize = JournalPagination.PageSize,
        QuickSearch = JournalFilterBar.QuickSearch,
        Sort = _journalSort,
        Filters = JournalFilterBar.BuildColumnFilters()
    };

    private QueryRequest BuildLedgerRequest() => new()
    {
        PageNumber = LedgerPagination.PageNumber,
        PageSize = LedgerPagination.PageSize,
        QuickSearch = LedgerFilterBar.QuickSearch,
        Sort = _ledgerSort,
        Filters = LedgerFilterBar.BuildColumnFilters()
    };

    private async Task SortJournalAsync(SortRequestArgs? args)
    {
        if (args == null) return;
        _journalSort = new SortDescriptor { FieldName = args.FieldName, Direction = args.Direction };
        JournalPagination.ResetToFirstPage();
        await LoadJournalPageAsync();
    }

    private async Task SortLedgerAsync(SortRequestArgs? args)
    {
        if (args == null) return;
        _ledgerSort = new SortDescriptor { FieldName = args.FieldName, Direction = args.Direction };
        LedgerPagination.ResetToFirstPage();
        await LoadLedgerPageAsync();
    }

    private async Task OpenInspectDrawerAsync(JournalEntryDto? entry)
    {
        if (entry == null) return;
        SelectedJournalEntry = entry;
        _drawerMode = 0;
        OnPropertyChanged(nameof(IsInspectMode));
        OnPropertyChanged(nameof(IsNewRealTxMode));
        OnPropertyChanged(nameof(CanAllocateSelected));
        OnPropertyChanged(nameof(CanReverseSelected));

        DrawerTitle = $"جزئیات سند — {entry.DocumentCode}";
        DrawerSubtitle = $"{entry.DirectionDisplay} | {entry.StatusDisplay}";
        AllocateTargetTask = null;
        AllocateAmountText = entry.UnallocatedAmount > 0m ? entry.UnallocatedAmount.ToString("0") : string.Empty;
        AllocateDescription = $"تخصیص سند {entry.DocumentCode}";
        ReverseReason = string.Empty;

        InspectedVirtualMovements.Clear();
        var movements = await _virtualTransactionService.GetByTransactionAsync(entry.TransactionId);
        foreach (var m in movements) InspectedVirtualMovements.Add(m);

        IsDrawerOpen = true;
    }

    private async Task OpenNewRealTxDrawerAsync()
    {
        await LoadLookupsAsync();
        _drawerMode = 1;
        OnPropertyChanged(nameof(IsInspectMode));
        OnPropertyChanged(nameof(IsNewRealTxMode));

        NewTxAmountText = string.Empty;
        NewTxAllocationAmountText = string.Empty;
        NewTxDatePersian = PersianDateHelper.ToPersianDate(DateTime.Now, includeTime: true);
        QuickPartyMembershipDatePersian = PersianDateHelper.ToPersianDate(DateTime.Now);
        NewTxScheduledTask = null;
        NewTxTrackingCode = string.Empty;
        NewTxDescription = string.Empty;
        IsQuickRealAccountOpen = HasNoRealAccounts;
        IsQuickCounterpartyOpen = HasNoCounterparties;
        IsQuickVirtualAccountOpen = false;
        DrawerTitle = "ثبت تراکنش واقعی صندوق";
        DrawerSubtitle = "ثبت واریز، برداشت یا انتقال بین حساب‌های بانکی صندوق";
        IsDrawerOpen = true;
    }

    private async Task CreateQuickRealAccountAsync()
    {
        if (string.IsNullOrWhiteSpace(QuickRealTitle))
        {
            _notification.ShowWarning("عنوان حساب بانکی یا صندوق نقدی را وارد کنید.");
            return;
        }

        var created = await _realAccountService.CreateAsync(new RealAccount
        {
            Title = QuickRealTitle,
            BankName = QuickRealBankName,
            AccountOrCardNumber = QuickRealAccountNumber
        });

        QuickRealTitle = string.Empty;
        QuickRealBankName = string.Empty;
        QuickRealAccountNumber = string.Empty;
        IsQuickRealAccountOpen = false;

        await LoadLookupsAsync();
        var match = ActiveRealAccounts.FirstOrDefault(r => r.Id == created.Id);
        if (match != null)
        {
            NewTxDestReal = match;
            NewTxSourceReal = match;
        }
        _notification.ShowSuccess($"حساب واقعی «{created.Title}» ایجاد و انتخاب شد.");
    }

    private async Task CreateQuickCounterpartyAsync()
    {
        if (!PersianDateHelper.TryParseFlexibleDateToUtc(QuickPartyMembershipDatePersian, endOfDay: false, out var membershipStartUtc))
        {
            _notification.ShowWarning("تاریخ عضویت طرف حساب نامعتبر است (مثال: 1405/09/26).");
            return;
        }
        var membershipLocalDate = membershipStartUtc.ToLocalTime().Date;
        var membershipDateUtc = membershipLocalDate == DateTime.Now.Date
            ? DateTime.UtcNow
            : DateTime.SpecifyKind(membershipLocalDate.AddHours(12), DateTimeKind.Local).ToUniversalTime();

        AccountParty created;
        if (QuickPartyIsIndividual)
        {
            if (string.IsNullOrWhiteSpace(QuickPartyFirstName) || string.IsNullOrWhiteSpace(QuickPartyLastName))
            {
                _notification.ShowWarning("نام و نام خانوادگی طرف حساب را وارد کنید.");
                return;
            }

            created = await _partyService.CreateIndividualAsync(new IndividualProfile
            {
                FirstName = QuickPartyFirstName,
                LastName = QuickPartyLastName,
                FatherName = QuickPartyFatherName,
                NationalId = QuickPartyNationalOrTaxId,
                PhoneNumber = QuickPartyPhone,
                Email = QuickPartyEmail,
                Address = QuickPartyAddress,
                ExternalBankCardOrIban = QuickPartyBankCardOrIban
            }, membershipDateUtc: membershipDateUtc);

            if (QuickPartyCreateSavings)
            {
                await _virtualAccountService.CreateAsync(new VirtualAccount
                {
                    Title = $"پس‌انداز {QuickPartyFirstName.Trim()} {QuickPartyLastName.Trim()}",
                    AccountType = VirtualAccountType.MemberPersonalBalance,
                    OwnerPartyId = created.Id
                });
            }
        }
        else
        {
            if (string.IsNullOrWhiteSpace(QuickPartyLegalName))
            {
                _notification.ShowWarning("نام قانونی سازمان / طرف حساب را وارد کنید.");
                return;
            }

            created = await _partyService.CreateOrganizationAsync(new OrganizationProfile
            {
                LegalName = QuickPartyLegalName,
                TradeName = QuickPartyTradeName,
                RegistrationNumber = QuickPartyRegistrationNumber,
                TaxId = QuickPartyNationalOrTaxId,
                PhoneNumber = QuickPartyPhone,
                Email = QuickPartyEmail,
                Address = QuickPartyAddress,
                ExternalBankCardOrIban = QuickPartyBankCardOrIban
            }, membershipDateUtc: membershipDateUtc);

            if (QuickPartyCreateSavings)
            {
                await _virtualAccountService.CreateAsync(new VirtualAccount
                {
                    Title = $"حساب {QuickPartyLegalName.Trim()}",
                    AccountType = VirtualAccountType.MemberPersonalBalance,
                    OwnerPartyId = created.Id
                });
            }
        }

        QuickPartyFirstName = string.Empty;
        QuickPartyLastName = string.Empty;
        QuickPartyFatherName = string.Empty;
        QuickPartyLegalName = string.Empty;
        QuickPartyTradeName = string.Empty;
        QuickPartyRegistrationNumber = string.Empty;
        QuickPartyNationalOrTaxId = string.Empty;
        QuickPartyPhone = string.Empty;
        QuickPartyEmail = string.Empty;
        QuickPartyAddress = string.Empty;
        QuickPartyBankCardOrIban = string.Empty;
        QuickPartyMembershipDatePersian = PersianDateHelper.ToPersianDate(DateTime.Now);
        IsQuickCounterpartyOpen = false;

        await LoadLookupsAsync();
        var match = Counterparties.FirstOrDefault(c => c.Party.Id == created.Id);
        if (match != null)
            NewTxParty = match;

        _notification.ShowSuccess("طرف حساب جدید ثبت و انتخاب شد.");
    }

    private async Task CreateQuickVirtualAccountAsync()
    {
        if (string.IsNullOrWhiteSpace(QuickVirtualTitle))
        {
            _notification.ShowWarning("عنوان حساب مجازی / سرفصل را وارد کنید.");
            return;
        }

        var ownerId = QuickVirtualOwner?.PartyId;
        if (QuickVirtualType.RequiresOwner && !ownerId.HasValue)
        {
            _notification.ShowWarning("برای این نوع حساب مجازی، انتخاب مالک الزامی است.");
            return;
        }

        var created = await _virtualAccountService.CreateAsync(new VirtualAccount
        {
            Title = QuickVirtualTitle.Trim(),
            AccountType = QuickVirtualType.AccountType,
            OwnerPartyId = ownerId
        });

        QuickVirtualTitle = string.Empty;
        IsQuickVirtualAccountOpen = false;

        await LoadLookupsAsync();
        var match = AllVirtualAccounts.FirstOrDefault(v => v.Id == created.Id);
        if (match != null)
            NewTxVirtualAccount = match;

        _notification.ShowSuccess($"سرفصل مجازی «{created.Title}» ایجاد و انتخاب شد.");
    }

    private async Task AllocatePendingAsync()
    {
        if (SelectedJournalEntry == null || AllocateTargetAccount == null) return;
        if (!CurrencyFormatHelper.TryParseAmount(AllocateAmountText, out var amount) || amount <= 0m)
        {
            _notification.ShowWarning("مبلغ تخصیص باید بزرگ‌تر از صفر باشد.");
            return;
        }

        await _virtualTransactionService.AllocateAsync(
            SelectedJournalEntry.TransactionId,
            AllocateTargetAccount.Id,
            amount,
            scheduledTaskId: AllocateTargetTask?.TaskId,
            description: AllocateDescription);

        _notification.ShowSuccess($"مبلغ {CurrencyFormatHelper.FormatRial(amount, true)} به حساب «{AllocateTargetAccount.Title}» تخصیص یافت.");
        await LoadAsync();
        var refreshed = JournalEntries.FirstOrDefault(j => j.TransactionId == SelectedJournalEntry.TransactionId);
        if (refreshed != null)
            await OpenInspectDrawerAsync(refreshed);
        else
            IsDrawerOpen = false;
    }

    private async Task ReverseTransactionAsync()
    {
        if (SelectedJournalEntry == null) return;
        await _transactionService.ReverseAsync(SelectedJournalEntry.TransactionId, ReverseReason);
        _notification.ShowSuccess($"سند {SelectedJournalEntry.DocumentCode} به‌صورت غیرمخرب برگشت داده شد.");
        IsDrawerOpen = false;
        await LoadAsync();
    }

    private async Task ReverseVirtualMovementAsync(VirtualLedgerEntryDto? entry)
    {
        if (entry == null) return;
        if (entry.TransactionType is not (VirtualTransactionType.AllocationFromUnallocated or VirtualTransactionType.VirtualTransfer))
        {
            _notification.ShowWarning("فقط حرکات تخصیص یا انتقال دفتری به‌صورت مستقیم از دفتر کل قابل برگشت هستند؛ برای تراکنش‌های واقعی از برگشت سند واقعی استفاده کنید.");
            return;
        }

        await _virtualTransactionService.ReverseAsync(entry.VirtualTransactionId, $"برگشت حرکت {entry.LedgerCode}");
        _notification.ShowSuccess($"حرکت دفتری {entry.LedgerCode} به‌صورت غیرمخرب برگشت داده شد.");
        await LoadAsync();
    }

    private async Task SubmitNewRealTxAsync()
    {
        if (!CurrencyFormatHelper.TryParseAmount(NewTxAmountText, out var amount) || amount <= 0m)
        {
            _notification.ShowWarning("مبلغ سند باید عددی مثبت باشد.");
            return;
        }

        if (!PersianDateHelper.TryParseFlexibleDateTimeToUtc(NewTxDatePersian, out var hasExplicitTime, out var occurredStartUtc))
        {
            _notification.ShowWarning("تاریخ و ساعت سند معتبر نیست (مثال: 1405/09/26 14:30).");
            return;
        }
        var localDate = occurredStartUtc.ToLocalTime().Date;
        var occurredUtc = hasExplicitTime
            ? occurredStartUtc
            : localDate == DateTime.Now.Date
                ? DateTime.UtcNow
                : DateTime.SpecifyKind(localDate.AddHours(12), DateTimeKind.Local).ToUniversalTime();

        var fund = await _fundContext.GetOrCreateFundPartyAsync();
        var direction = NewTxDirection;
        var counterpartyId = NewTxParty?.Party.Id;
        var trackingSnapshot = NewTxTrackingCode;
        string? smsDescription = null;
        Transaction? recordedTx = null;

        switch (direction)
        {
            case TransactionDirection.Inbound:
                if (NewTxParty == null || NewTxDestReal == null)
                {
                    _notification.ShowWarning("پرداخت‌کننده و حساب بانکی مقصد را انتخاب کنید.");
                    return;
                }

                decimal? partialAllocation = null;
                if (!string.IsNullOrWhiteSpace(NewTxAllocationAmountText))
                {
                    if (!CurrencyFormatHelper.TryParseAmount(NewTxAllocationAmountText, out var alloc) || alloc <= 0m || alloc > amount)
                    {
                        _notification.ShowWarning("مبلغ تخصیص مستقیم باید بزرگ‌تر از صفر و حداکثر برابر مبلغ کل سند باشد.");
                        return;
                    }
                    partialAllocation = alloc;
                }

                smsDescription = string.IsNullOrWhiteSpace(NewTxDescription) ? "واریز به صندوق" : NewTxDescription.Trim();
                var inTx = new Transaction
                {
                    Amount = amount,
                    SourcePartyId = NewTxParty.Party.Id,
                    DestinationPartyId = fund.Id,
                    DestinationRealAccountId = NewTxDestReal.Id,
                    PaymentMethod = NewTxPaymentMethod,
                    TrackingCode = trackingSnapshot,
                    Description = smsDescription,
                    OccurredAtUtc = occurredUtc
                };
                if (NewTxVirtualAccount != null && NewTxVirtualAccount.AccountType != VirtualAccountType.UnallocatedHolding)
                {
                    recordedTx = await _transactionService.RecordInboundAndAllocateAsync(
                        inTx,
                        NewTxVirtualAccount.Id,
                        allocationAmount: partialAllocation,
                        scheduledTaskId: NewTxScheduledTask?.TaskId,
                        allocationDescription: inTx.Description);
                }
                else
                {
                    recordedTx = await _transactionService.RecordInboundAsync(inTx);
                }
                break;

            case TransactionDirection.Outbound:
                if (NewTxParty == null || NewTxSourceReal == null || NewTxVirtualAccount == null)
                {
                    _notification.ShowWarning("دریافت‌کننده، حساب بانکی مبدأ و سرفصل مجازی را انتخاب کنید.");
                    return;
                }
                smsDescription = string.IsNullOrWhiteSpace(NewTxDescription) ? "پرداخت از صندوق" : NewTxDescription.Trim();
                var outTx = new Transaction
                {
                    Amount = amount,
                    SourcePartyId = fund.Id,
                    DestinationPartyId = NewTxParty.Party.Id,
                    SourceRealAccountId = NewTxSourceReal.Id,
                    PaymentMethod = NewTxPaymentMethod,
                    TrackingCode = trackingSnapshot,
                    Description = smsDescription,
                    OccurredAtUtc = occurredUtc
                };
                recordedTx = await _transactionService.RecordOutboundAsync(outTx, NewTxVirtualAccount.Id, scheduledTaskId: NewTxScheduledTask?.TaskId);
                break;

            case TransactionDirection.InternalRealTransfer:
                if (NewTxSourceReal == null || NewTxDestReal == null)
                {
                    _notification.ShowWarning("حساب بانکی مبدأ و مقصد را انتخاب کنید.");
                    return;
                }
                var intTx = new Transaction
                {
                    Amount = amount,
                    SourcePartyId = fund.Id,
                    DestinationPartyId = fund.Id,
                    SourceRealAccountId = NewTxSourceReal.Id,
                    DestinationRealAccountId = NewTxDestReal.Id,
                    PaymentMethod = NewTxPaymentMethod,
                    TrackingCode = trackingSnapshot,
                    Description = string.IsNullOrWhiteSpace(NewTxDescription) ? "انتقال بین حساب‌های صندوق" : NewTxDescription,
                    OccurredAtUtc = occurredUtc
                };
                await _transactionService.RecordInternalTransferAsync(intTx);
                break;
        }

        _notification.ShowSuccess("تراکنش جدید با موفقیت ثبت شد.");
        IsDrawerOpen = false;
        await LoadAsync();

        if (direction is TransactionDirection.Inbound or TransactionDirection.Outbound
            && counterpartyId.HasValue
            && counterpartyId.Value != fund.Id)
        {
            _ = SendSmsSafeAsync(new SmsEventNotificationRequest
            {
                EventType = SmsEventType.RealTransaction,
                RecipientPartyId = counterpartyId.Value,
                FundName = _fundContext.FundName,
                Amount = amount,
                Title = direction == TransactionDirection.Inbound ? "دریافت وجه" : "پرداخت وجه",
                EventDateUtc = occurredUtc,
                TrackingCode = trackingSnapshot,
                Description = smsDescription,
                RelatedTransactionId = recordedTx?.Id
            });
        }
    }

    // ------------------------------------------------------------------
    // Inline Editable Balanced Voucher Grid Logic
    // ------------------------------------------------------------------

    private void InitializeDefaultVoucherRows()
    {
        VoucherLines.Clear();
        VoucherLines.Add(new VoucherLineItem(1, RecalculateVoucherBalance));
        VoucherLines.Add(new VoucherLineItem(2, RecalculateVoucherBalance));
        RecalculateVoucherBalance();
    }

    private void AddVoucherRow()
    {
        VoucherLines.Add(new VoucherLineItem(VoucherLines.Count + 1, RecalculateVoucherBalance));
        RecalculateVoucherBalance();
    }

    private void RemoveVoucherRow(VoucherLineItem? line)
    {
        if (line == null || VoucherLines.Count <= 2) return;
        VoucherLines.Remove(line);
        for (int i = 0; i < VoucherLines.Count; i++)
            VoucherLines[i].RowNumber = i + 1;
        RecalculateVoucherBalance();
    }

    private void RecalculateVoucherBalance()
    {
        VoucherTotalDebit = VoucherLines.Sum(l => l.Debit);
        VoucherTotalCredit = VoucherLines.Sum(l => l.Credit);
        VoucherDifference = Math.Abs(VoucherTotalDebit - VoucherTotalCredit);

        var anyBothSides = VoucherLines.Any(l => l.HasBothSidesError);
        var activeRows = VoucherLines.Where(l => l.Debit > 0m || l.Credit > 0m).ToList();
        var missingAccount = activeRows.Any(l => !l.VirtualAccountId.HasValue);

        if (anyBothSides)
        {
            IsVoucherBalanced = false;
            VoucherValidationError = "خطای تراز ردیف: در یک ردیف سند نمی‌توان هم‌زمان مبلغ بدهکار و بستانکار وارد کرد.";
        }
        else if (VoucherDifference > 0m)
        {
            IsVoucherBalanced = false;
            VoucherValidationError = $"سند تراز نیست! اختلاف جمع بدهکار و بستانکار برابر {CurrencyFormatHelper.FormatRial(VoucherDifference, true)} است.";
        }
        else if (activeRows.Count == 0 || VoucherTotalDebit == 0m)
        {
            IsVoucherBalanced = false;
            VoucherValidationError = "حداقل دو ردیف متوازن بدهکار و بستانکار با مبلغ بزرگ‌تر از صفر وارد کنید.";
        }
        else if (missingAccount)
        {
            IsVoucherBalanced = false;
            VoucherValidationError = "برای تمام ردیف‌های دارای مبلغ، حساب معین / مجازی را انتخاب کنید.";
        }
        else
        {
            IsVoucherBalanced = true;
            VoucherValidationError = null;
        }

        RelayCommand.RaiseCanExecuteChanged();
    }

    private async Task PostBalancedVoucherAsync()
    {
        RecalculateVoucherBalance();
        if (!IsVoucherBalanced)
        {
            _notification.ShowError(VoucherValidationError ?? "سند تراز نیست.");
            return;
        }

        // Convert balanced debit/credit legs into VirtualTransaction transfers (Debit source -> Credit destination)
        var debits = VoucherLines
            .Where(l => l.Debit > 0m && l.VirtualAccountId.HasValue)
            .Select(l => (AccountId: l.VirtualAccountId!.Value, Remaining: l.Debit, Desc: l.Description))
            .ToList();

        var credits = VoucherLines
            .Where(l => l.Credit > 0m && l.VirtualAccountId.HasValue)
            .Select(l => (AccountId: l.VirtualAccountId!.Value, Remaining: l.Credit, Desc: l.Description))
            .ToList();

        int dIdx = 0;
        int cIdx = 0;
        int postedCount = 0;

        while (dIdx < debits.Count && cIdx < credits.Count)
        {
            var d = debits[dIdx];
            var c = credits[cIdx];
            var transferAmount = Math.Min(d.Remaining, c.Remaining);

            if (d.AccountId == c.AccountId)
                throw new InvalidOperationException("حساب بدهکار و بستانکار در یک جفت انتقال نمی‌توانند یکسان باشند.");

            var memo = string.Join(" — ", new[] { VoucherHeaderTitle, d.Desc, c.Desc }.Where(s => !string.IsNullOrWhiteSpace(s)));
            await _virtualTransactionService.TransferAsync(
                sourceVirtualAccountId: d.AccountId,
                destinationVirtualAccountId: c.AccountId,
                amount: transferAmount,
                scheduledTaskId: null,
                description: memo);

            postedCount++;
            debits[dIdx] = (d.AccountId, d.Remaining - transferAmount, d.Desc);
            credits[cIdx] = (c.AccountId, c.Remaining - transferAmount, c.Desc);

            if (debits[dIdx].Remaining == 0m) dIdx++;
            if (credits[cIdx].Remaining == 0m) cIdx++;
        }

        _notification.ShowSuccess($"سند حسابداری تراز با {postedCount} حرکت دفتری با موفقیت در دفتر کل ثبت شد.");
        InitializeDefaultVoucherRows();
        await LoadAsync();
        ActiveTabIndex = 1;
    }

    private Task ExportActiveTabAsync(bool allFiltered, bool isXlsx) =>
        ActiveTabIndex == 1
            ? ExportLedgerAsync(allFiltered, isXlsx)
            : ExportJournalAsync(allFiltered, isXlsx);

    private Task PrintActiveTabAsync() =>
        ActiveTabIndex == 1
            ? PrintLedgerAsync()
            : PrintJournalAsync();

    private async Task ExportJournalAsync(bool allFiltered, bool isXlsx)
    {
        var rows = allFiltered
            ? await _queryService.ExportJournalEntriesAsync(BuildJournalRequest())
            : JournalEntries.ToList();

        var scopeLabel = allFiltered ? "تمام نتایج فیلترشده از بک‌اند" : $"صفحه {JournalPagination.PageNumber} از {JournalPagination.TotalPages}";
        var ext = isXlsx ? ".xlsx" : ".csv";
        var filter = isXlsx ? "فایل اکسل (*.xlsx)|*.xlsx" : "فایل متنی فارسی (*.csv)|*.csv";
        var path = ExportDialogHelper.PromptSavePath($"دفتر_اسناد_{DateTime.Now:yyyyMMdd_HHmm}", ext, filter);
        if (string.IsNullOrWhiteSpace(path)) return;

        var options = new ReportExportOptions("گزارش اسناد و تراکنش‌های صندوق", scopeLabel, JournalFilterBar.GetActiveSummaries());
        var cols = GetJournalExportColumns();

        if (isXlsx) _exportService.ExportXlsx(path, rows, cols, options);
        else _exportService.ExportCsv(path, rows, cols, options);

        _notification.ShowSuccess($"گزارش ذخیره شد:\n{path}");
    }

    private async Task ExportLedgerAsync(bool allFiltered, bool isXlsx)
    {
        var rows = allFiltered
            ? await _queryService.ExportVirtualLedgerAsync(BuildLedgerRequest())
            : VirtualLedgerEntries.ToList();

        var scopeLabel = allFiltered ? "تمام نتایج فیلترشده از بک‌اند" : $"صفحه {LedgerPagination.PageNumber} از {LedgerPagination.TotalPages}";
        var ext = isXlsx ? ".xlsx" : ".csv";
        var filter = isXlsx ? "فایل اکسل (*.xlsx)|*.xlsx" : "فایل متنی فارسی (*.csv)|*.csv";
        var path = ExportDialogHelper.PromptSavePath($"دفتر_کل_{DateTime.Now:yyyyMMdd_HHmm}", ext, filter);
        if (string.IsNullOrWhiteSpace(path)) return;

        var options = new ReportExportOptions("گزارش دفتر کل و معین (حرکات مجازی)", scopeLabel, LedgerFilterBar.GetActiveSummaries());
        var cols = GetLedgerExportColumns();

        if (isXlsx) _exportService.ExportXlsx(path, rows, cols, options);
        else _exportService.ExportCsv(path, rows, cols, options);

        _notification.ShowSuccess($"گزارش ذخیره شد:\n{path}");
    }

    private async Task PrintJournalAsync()
    {
        var rows = await _queryService.ExportJournalEntriesAsync(BuildJournalRequest());
        var options = new ReportExportOptions("گزارش اسناد حسابداری صندوق", "تمام نتایج فیلترشده از بک‌اند", JournalFilterBar.GetActiveSummaries());
        _exportService.ShowPrintPreview(rows, GetJournalExportColumns(), options);
    }

    private async Task PrintLedgerAsync()
    {
        var rows = await _queryService.ExportVirtualLedgerAsync(BuildLedgerRequest());
        var options = new ReportExportOptions("گزارش دفتر کل و معین صندوق", "تمام نتایج فیلترشده از بک‌اند", LedgerFilterBar.GetActiveSummaries());
        _exportService.ShowPrintPreview(rows, GetLedgerExportColumns(), options);
    }

    private static IReadOnlyList<ExportColumn<JournalEntryDto>> GetJournalExportColumns() => new[]
    {
        new ExportColumn<JournalEntryDto>("شماره سند", x => x.DocumentCode),
        new ExportColumn<JournalEntryDto>("تاریخ", x => PersianDateHelper.ToPersianDate(x.OccurredAtUtc, true)),
        new ExportColumn<JournalEntryDto>("نوع عملیات", x => x.DirectionDisplay),
        new ExportColumn<JournalEntryDto>("طرف مبدأ", x => x.SourcePartyName),
        new ExportColumn<JournalEntryDto>("طرف مقصد", x => x.DestinationPartyName),
        new ExportColumn<JournalEntryDto>("حساب واقعی مبدأ", x => x.SourceRealAccountTitle ?? "—"),
        new ExportColumn<JournalEntryDto>("حساب واقعی مقصد", x => x.DestinationRealAccountTitle ?? "—"),
        new ExportColumn<JournalEntryDto>("روش پرداخت", x => x.PaymentMethodText),
        new ExportColumn<JournalEntryDto>("کد پیگیری", x => x.TrackingCode ?? "—"),
        new ExportColumn<JournalEntryDto>("مبلغ کل (ریال)", x => x.Amount, IsNumeric: true, IncludeInSum: true),
        new ExportColumn<JournalEntryDto>("بدهکار / خروجی", x => x.DebitAmount, IsNumeric: true, IncludeInSum: true),
        new ExportColumn<JournalEntryDto>("بستانکار / ورودی", x => x.CreditAmount, IsNumeric: true, IncludeInSum: true),
        new ExportColumn<JournalEntryDto>("معلق تخصیص‌نیافته", x => x.UnallocatedAmount, IsNumeric: true, IncludeInSum: true),
        new ExportColumn<JournalEntryDto>("وضعیت", x => x.StatusDisplay),
        new ExportColumn<JournalEntryDto>("سند برگشتی مرجع", x => x.ReversedTransactionId?.ToString() ?? "—"),
        new ExportColumn<JournalEntryDto>("شرح", x => x.Description ?? string.Empty)
    };

    private static IReadOnlyList<ExportColumn<VirtualLedgerEntryDto>> GetLedgerExportColumns() => new[]
    {
        new ExportColumn<VirtualLedgerEntryDto>("کد ردیف", x => x.LedgerCode),
        new ExportColumn<VirtualLedgerEntryDto>("تاریخ", x => PersianDateHelper.ToPersianDate(x.OccurredAtUtc, true)),
        new ExportColumn<VirtualLedgerEntryDto>("نوع حرکت", x => x.TransactionTypeDisplay),
        new ExportColumn<VirtualLedgerEntryDto>("حساب مبدأ (بدهکار)", x => x.SourceAccountTitle),
        new ExportColumn<VirtualLedgerEntryDto>("حساب مقصد (بستانکار)", x => x.DestinationAccountTitle),
        new ExportColumn<VirtualLedgerEntryDto>("مبلغ (ریال)", x => x.Amount, IsNumeric: true, IncludeInSum: true),
        new ExportColumn<VirtualLedgerEntryDto>("وظیفه / قسط مرتبط", x => x.ScheduledTaskTitle ?? "—"),
        new ExportColumn<VirtualLedgerEntryDto>("وضعیت", x => x.StatusDisplay),
        new ExportColumn<VirtualLedgerEntryDto>("شناسه سند واقعی مرتبط", x => x.RelatedTransactionId?.ToString() ?? "—"),
        new ExportColumn<VirtualLedgerEntryDto>("شناسه حرکت برگشتی مرجع", x => x.ReversedVirtualTransactionId?.ToString() ?? "—"),
        new ExportColumn<VirtualLedgerEntryDto>("شرح", x => x.Description ?? string.Empty)
    };

    private static IReadOnlyList<FilterColumnDefinition> BuildJournalFilterColumns() => new[]
    {
        new FilterColumnDefinition { FieldName = nameof(JournalEntryDto.DocumentCode), DisplayLabel = "شماره سند", DataType = FilterDataType.Text },
        new FilterColumnDefinition { FieldName = nameof(JournalEntryDto.SourcePartyName), DisplayLabel = "طرف حساب مبدأ", DataType = FilterDataType.Text },
        new FilterColumnDefinition { FieldName = nameof(JournalEntryDto.DestinationPartyName), DisplayLabel = "طرف حساب مقصد", DataType = FilterDataType.Text },
        new FilterColumnDefinition { FieldName = nameof(JournalEntryDto.RealAccountTitle), DisplayLabel = "حساب واقعی صندوق", DataType = FilterDataType.Text },
        new FilterColumnDefinition { FieldName = nameof(JournalEntryDto.TrackingCode), DisplayLabel = "کد پیگیری", DataType = FilterDataType.Text },
        new FilterColumnDefinition { FieldName = nameof(JournalEntryDto.Description), DisplayLabel = "شرح سند", DataType = FilterDataType.Text },
        new FilterColumnDefinition
        {
            FieldName = nameof(JournalEntryDto.PaymentMethod),
            DisplayLabel = "روش پرداخت",
            DataType = FilterDataType.Selection,
            Choices = new[]
            {
                new FilterChoiceItem(PaymentMethodDisplay.Cash.ToString(), "نقدی"),
                new FilterChoiceItem(PaymentMethodDisplay.CardToCard.ToString(), "کارت‌به‌کارت"),
                new FilterChoiceItem(PaymentMethodDisplay.BankTransfer.ToString(), "حواله بانکی"),
                new FilterChoiceItem(PaymentMethodDisplay.PayaOrSatna.ToString(), "پایا / ساتنا"),
                new FilterChoiceItem(PaymentMethodDisplay.Check.ToString(), "چک"),
                new FilterChoiceItem(PaymentMethodDisplay.OnlineGateway.ToString(), "درگاه اینترنتی"),
                new FilterChoiceItem(PaymentMethodDisplay.Other.ToString(), "سایر")
            }
        },
        new FilterColumnDefinition
        {
            FieldName = nameof(JournalEntryDto.Direction),
            DisplayLabel = "نوع تراکنش",
            DataType = FilterDataType.Selection,
            Choices = new[]
            {
                new FilterChoiceItem(TransactionDirection.Inbound.ToString(), "واریز (ورودی)"),
                new FilterChoiceItem(TransactionDirection.Outbound.ToString(), "پرداخت / برداشت (خروجی)"),
                new FilterChoiceItem(TransactionDirection.InternalRealTransfer.ToString(), "انتقال داخلی")
            }
        },
        new FilterColumnDefinition
        {
            FieldName = nameof(JournalEntryDto.Status),
            DisplayLabel = "وضعیت سند",
            DataType = FilterDataType.Selection,
            Choices = new[]
            {
                new FilterChoiceItem(TransactionStatus.Posted.ToString(), "ثبت‌شده"),
                new FilterChoiceItem(TransactionStatus.Reversed.ToString(), "برگشت‌خورده")
            }
        },
        new FilterColumnDefinition { FieldName = nameof(JournalEntryDto.Amount), DisplayLabel = "مبلغ کل (ریال)", DataType = FilterDataType.Numeric },
        new FilterColumnDefinition { FieldName = nameof(JournalEntryDto.UnallocatedAmount), DisplayLabel = "مبلغ تخصیص‌نیافته", DataType = FilterDataType.Numeric },
        new FilterColumnDefinition { FieldName = nameof(JournalEntryDto.OccurredAtUtc), DisplayLabel = "تاریخ ثبت", DataType = FilterDataType.Date }
    };

    private static IReadOnlyList<FilterColumnDefinition> BuildLedgerFilterColumns() => new[]
    {
        new FilterColumnDefinition { FieldName = nameof(VirtualLedgerEntryDto.LedgerCode), DisplayLabel = "کد ردیف دفتر", DataType = FilterDataType.Text },
        new FilterColumnDefinition { FieldName = nameof(VirtualLedgerEntryDto.SourceAccountTitle), DisplayLabel = "حساب مبدأ (بدهکار)", DataType = FilterDataType.Text },
        new FilterColumnDefinition { FieldName = nameof(VirtualLedgerEntryDto.DestinationAccountTitle), DisplayLabel = "حساب مقصد (بستانکار)", DataType = FilterDataType.Text },
        new FilterColumnDefinition { FieldName = nameof(VirtualLedgerEntryDto.ScheduledTaskTitle), DisplayLabel = "وظیفه / قسط مرتبط", DataType = FilterDataType.Text },
        new FilterColumnDefinition { FieldName = nameof(VirtualLedgerEntryDto.Description), DisplayLabel = "شرح", DataType = FilterDataType.Text },
        new FilterColumnDefinition
        {
            FieldName = nameof(VirtualLedgerEntryDto.TransactionType),
            DisplayLabel = "نوع حرکت دفتری",
            DataType = FilterDataType.Selection,
            Choices = new[]
            {
                new FilterChoiceItem(VirtualTransactionType.InboundToUnallocated.ToString(), "ورود به حساب معلق"),
                new FilterChoiceItem(VirtualTransactionType.AllocationFromUnallocated.ToString(), "تخصیص از حساب معلق"),
                new FilterChoiceItem(VirtualTransactionType.VirtualTransfer.ToString(), "انتقال دفتری / معین"),
                new FilterChoiceItem(VirtualTransactionType.OutboundFromVirtual.ToString(), "خروج از حساب مجازی"),
                new FilterChoiceItem(VirtualTransactionType.Reversal.ToString(), "سند برگشتی")
            }
        },
        new FilterColumnDefinition
        {
            FieldName = nameof(VirtualLedgerEntryDto.Status),
            DisplayLabel = "وضعیت",
            DataType = FilterDataType.Selection,
            Choices = new[]
            {
                new FilterChoiceItem(TransactionStatus.Posted.ToString(), "ثبت‌شده"),
                new FilterChoiceItem(TransactionStatus.Reversed.ToString(), "برگشت‌خورده")
            }
        },
        new FilterColumnDefinition { FieldName = nameof(VirtualLedgerEntryDto.Amount), DisplayLabel = "مبلغ (ریال)", DataType = FilterDataType.Numeric },
        new FilterColumnDefinition { FieldName = nameof(VirtualLedgerEntryDto.OccurredAtUtc), DisplayLabel = "تاریخ", DataType = FilterDataType.Date }
    };

    private async Task SendSmsSafeAsync(SmsEventNotificationRequest request)
    {
        try
        {
            await _smsService.SendEventNotificationAsync(request);
        }
        catch (Exception ex)
        {
            App.LogException($"AccountingDocumentsViewModel.SendSmsSafeAsync({request.EventType})", ex);
        }
    }

    public void CloseDrawer() => IsDrawerOpen = false;
}
