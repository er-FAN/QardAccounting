using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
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

public sealed class MembersAndAccountsViewModel : ObservableObject, INavigableViewModel
{
    private readonly IAccountingQueryService _queryService;
    private readonly IPartyService _partyService;
    private readonly IVirtualAccountService _virtualAccountService;
    private readonly IRealAccountService _realAccountService;
    private readonly ITransactionService _transactionService;
    private readonly IVirtualTransactionService _virtualTransactionService;
    private readonly IFundContextService _fundContext;
    private readonly IReportExportService _exportService;
    private readonly INotificationService _notification;
    private readonly ISmsService _smsService;
    private readonly SemaphoreSlim _loadGate = new(1, 1);

    private SortDescriptor _currentSort = new() { FieldName = nameof(PartySummaryDto.MemberCode), Direction = SortDirection.Ascending };
    private PartySummaryDto? _selectedParty;
    private bool _isLoading;
    private decimal _totalSavingsSum;
    private decimal _totalLoansRemainingSum;

    // Side Drawer state
    private bool _isDrawerOpen;
    private string _drawerTitle = string.Empty;
    private string? _drawerSubtitle;
    private int _drawerMode; // 0 = Detail & Savings/Deposit/Withdraw, 1 = Create/Edit Member

    // Create/Edit Member form
    private bool _isEditingExisting;
    private Guid? _editingPartyId;
    private bool _isIndividualMode = true;
    private string _firstName = string.Empty;
    private string _lastName = string.Empty;
    private string _fatherName = string.Empty;
    private string _legalName = string.Empty;
    private string _tradeName = string.Empty;
    private string _registrationNumber = string.Empty;
    private string _nationalOrTaxId = string.Empty;
    private string _phoneNumber = string.Empty;
    private string _email = string.Empty;
    private string _address = string.Empty;
    private string _bankCardOrIban = string.Empty;
    private string _membershipDatePersian = PersianDateHelper.ToPersianDate(DateTime.Now);

    // Member Virtual Accounts & Ledger
    private bool _isNewVirtualAccountOpen;
    private VirtualAccount? _selectedMemberAccount;
    private string _newVirtualAccountTitle = string.Empty;
    private VirtualAccountTypeOption _newVirtualAccountType;

    // Deposit / Withdrawal form inside Drawer
    private bool _isDepositOperation = true;
    private RealAccount? _selectedRealAccount;
    private string _operationAmountText = string.Empty;
    private string _operationDatePersian = PersianDateHelper.ToPersianDate(DateTime.Now, includeTime: true);
    private PaymentMethodDisplay _selectedPaymentMethod = PaymentMethodDisplay.CardToCard;
    private string _trackingCode = string.Empty;
    private string _operationDescription = string.Empty;

    // Quick Real Account creation inside Drawer
    private bool _isQuickRealOpen;
    private string _quickRealTitle = string.Empty;
    private string _quickRealBankName = string.Empty;
    private string _quickRealAccountNumber = string.Empty;

    public MembersAndAccountsViewModel(
        IAccountingQueryService queryService,
        IPartyService partyService,
        IVirtualAccountService virtualAccountService,
        IRealAccountService realAccountService,
        ITransactionService transactionService,
        IVirtualTransactionService virtualTransactionService,
        IFundContextService fundContext,
        IReportExportService exportService,
        INotificationService notification,
        ISmsService smsService)
    {
        _queryService = queryService;
        _partyService = partyService;
        _virtualAccountService = virtualAccountService;
        _realAccountService = realAccountService;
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
        OpenNewMemberDrawerCommand = new RelayCommand(OpenNewMemberDrawer);
        OpenEditMemberDrawerCommand = new RelayCommand(p => OpenEditMemberDrawer(p as PartySummaryDto ?? SelectedParty));
        OpenMemberDetailCommand = new AsyncRelayCommand(p => OpenMemberDetailDrawerAsync(p as PartySummaryDto ?? SelectedParty), onError: ex => _notification.ShowError(ex.Message));
        CloseDrawerCommand = new RelayCommand(CloseDrawer);

        SaveMemberCommand = new AsyncRelayCommand(SaveMemberAsync, onError: ex => _notification.ShowError(ex.Message));
        TogglePartyActiveCommand = new AsyncRelayCommand(TogglePartyActiveAsync, onError: ex => _notification.ShowError(ex.Message));
        MemberVirtualAccountTypes = new List<VirtualAccountTypeOption>
        {
            new(VirtualAccountType.MemberPersonalBalance, "حساب پس‌انداز / سپرده عضو", RequiresOwner: true, AllowsOptionalOwner: false),
            new(VirtualAccountType.PrepaymentCredit, "حساب اعتبار پیش‌پرداخت عضو", RequiresOwner: true, AllowsOptionalOwner: false),
            new(VirtualAccountType.Other, "سرفصل اختصاصی عضو", RequiresOwner: false, AllowsOptionalOwner: true)
        };
        _newVirtualAccountType = MemberVirtualAccountTypes[0];

        ToggleNewVirtualAccountCommand = new RelayCommand(() => IsNewVirtualAccountOpen = !IsNewVirtualAccountOpen);
        OpenSavingsAccountCommand = new AsyncRelayCommand(OpenSavingsAccountAsync, onError: ex => _notification.ShowError(ex.Message));
        SubmitDepositOrWithdrawCommand = new AsyncRelayCommand(SubmitDepositOrWithdrawAsync, onError: ex => _notification.ShowError(ex.Message));
        ToggleQuickRealCommand = new RelayCommand(() => IsQuickRealOpen = !IsQuickRealOpen);
        CreateQuickRealCommand = new AsyncRelayCommand(CreateQuickRealAsync, onError: ex => _notification.ShowError(ex.Message));

        ExportCurrentPageXlsxCommand = new AsyncRelayCommand(() => ExportAsync(allFiltered: false, isXlsx: true), onError: ex => _notification.ShowError(ex.Message));
        ExportAllFilteredXlsxCommand = new AsyncRelayCommand(() => ExportAsync(allFiltered: true, isXlsx: true), onError: ex => _notification.ShowError(ex.Message));
        ExportAllFilteredCsvCommand = new AsyncRelayCommand(() => ExportAsync(allFiltered: true, isXlsx: false), onError: ex => _notification.ShowError(ex.Message));
        PrintReportCommand = new AsyncRelayCommand(PrintFilteredAsync, onError: ex => _notification.ShowError(ex.Message));
    }

    public string SectionTitle => "اعضا و حساب‌های پس‌انداز / سپرده";

    public AdvancedFilterViewModel FilterBar { get; }
    public PaginationViewModel Pagination { get; }

    public ObservableCollection<PartySummaryDto> Members { get; } = new();
    public ObservableCollection<VirtualAccount> MemberAccounts { get; } = new();
    public ObservableCollection<VirtualLedgerEntryDto> AccountLedger { get; } = new();
    public ObservableCollection<RealAccount> ActiveRealAccounts { get; } = new();

    public IReadOnlyList<PaymentMethodDisplay> PaymentMethods { get; } = Enum.GetValues<PaymentMethodDisplay>();
    public IReadOnlyList<VirtualAccountTypeOption> MemberVirtualAccountTypes { get; }

    public ICommand RefreshCommand { get; }
    public ICommand SortCommand { get; }
    public ICommand OpenNewMemberDrawerCommand { get; }
    public ICommand OpenEditMemberDrawerCommand { get; }
    public ICommand OpenMemberDetailCommand { get; }
    public ICommand CloseDrawerCommand { get; }
    public ICommand SaveMemberCommand { get; }
    public ICommand TogglePartyActiveCommand { get; }
    public ICommand ToggleNewVirtualAccountCommand { get; }
    public ICommand OpenSavingsAccountCommand { get; }
    public ICommand SubmitDepositOrWithdrawCommand { get; }
    public ICommand ToggleQuickRealCommand { get; }
    public ICommand CreateQuickRealCommand { get; }
    public ICommand ExportCurrentPageXlsxCommand { get; }
    public ICommand ExportAllFilteredXlsxCommand { get; }
    public ICommand ExportAllFilteredCsvCommand { get; }
    public ICommand PrintReportCommand { get; }

    public bool IsLoading { get => _isLoading; private set => SetProperty(ref _isLoading, value); }
    public decimal TotalSavingsSum { get => _totalSavingsSum; private set => SetProperty(ref _totalSavingsSum, value); }
    public decimal TotalLoansRemainingSum { get => _totalLoansRemainingSum; private set => SetProperty(ref _totalLoansRemainingSum, value); }

    public PartySummaryDto? SelectedParty
    {
        get => _selectedParty;
        set => SetProperty(ref _selectedParty, value);
    }

    public bool IsDrawerOpen { get => _isDrawerOpen; set => SetProperty(ref _isDrawerOpen, value); }
    public string DrawerTitle { get => _drawerTitle; set => SetProperty(ref _drawerTitle, value); }
    public string? DrawerSubtitle { get => _drawerSubtitle; set => SetProperty(ref _drawerSubtitle, value); }
    public bool IsDetailDrawerMode => _drawerMode == 0;
    public bool IsFormDrawerMode => _drawerMode == 1;

    public bool IsEditingExisting { get => _isEditingExisting; set => SetProperty(ref _isEditingExisting, value); }
    public bool IsIndividualMode
    {
        get => _isIndividualMode;
        set
        {
            if (SetProperty(ref _isIndividualMode, value))
                OnPropertyChanged(nameof(IsOrganizationMode));
        }
    }
    public bool IsOrganizationMode
    {
        get => !IsIndividualMode;
        set
        {
            if (value) IsIndividualMode = false;
        }
    }

    public string FirstName { get => _firstName; set => SetProperty(ref _firstName, value); }
    public string LastName { get => _lastName; set => SetProperty(ref _lastName, value); }
    public string FatherName { get => _fatherName; set => SetProperty(ref _fatherName, value); }
    public string LegalName { get => _legalName; set => SetProperty(ref _legalName, value); }
    public string TradeName { get => _tradeName; set => SetProperty(ref _tradeName, value); }
    public string RegistrationNumber { get => _registrationNumber; set => SetProperty(ref _registrationNumber, value); }
    public string NationalOrTaxId { get => _nationalOrTaxId; set => SetProperty(ref _nationalOrTaxId, value); }
    public string PhoneNumber { get => _phoneNumber; set => SetProperty(ref _phoneNumber, value); }
    public string Email { get => _email; set => SetProperty(ref _email, value); }
    public string Address { get => _address; set => SetProperty(ref _address, value); }
    public string BankCardOrIban { get => _bankCardOrIban; set => SetProperty(ref _bankCardOrIban, value); }
    public string MembershipDatePersian { get => _membershipDatePersian; set => SetProperty(ref _membershipDatePersian, value); }

    public VirtualAccount? SelectedMemberAccount
    {
        get => _selectedMemberAccount;
        set
        {
            if (SetProperty(ref _selectedMemberAccount, value))
                _ = LoadAccountLedgerSafelyAsync();
        }
    }

    public bool IsNewVirtualAccountOpen { get => _isNewVirtualAccountOpen; set => SetProperty(ref _isNewVirtualAccountOpen, value); }
    public string NewVirtualAccountTitle { get => _newVirtualAccountTitle; set => SetProperty(ref _newVirtualAccountTitle, value); }
    public VirtualAccountTypeOption NewVirtualAccountType { get => _newVirtualAccountType; set => SetProperty(ref _newVirtualAccountType, value); }

    public bool IsDepositOperation
    {
        get => _isDepositOperation;
        set
        {
            if (SetProperty(ref _isDepositOperation, value))
                OnPropertyChanged(nameof(IsWithdrawOperation));
        }
    }
    public bool IsWithdrawOperation
    {
        get => !_isDepositOperation;
        set
        {
            if (value) IsDepositOperation = false;
            else IsDepositOperation = true;
        }
    }

    public RealAccount? SelectedRealAccount { get => _selectedRealAccount; set => SetProperty(ref _selectedRealAccount, value); }
    public string OperationAmountText { get => _operationAmountText; set => SetProperty(ref _operationAmountText, value); }
    public string OperationDatePersian { get => _operationDatePersian; set => SetProperty(ref _operationDatePersian, value); }
    public PaymentMethodDisplay SelectedPaymentMethod { get => _selectedPaymentMethod; set => SetProperty(ref _selectedPaymentMethod, value); }
    public string TrackingCode { get => _trackingCode; set => SetProperty(ref _trackingCode, value); }
    public string OperationDescription { get => _operationDescription; set => SetProperty(ref _operationDescription, value); }

    public bool HasNoRealAccounts => ActiveRealAccounts.Count == 0;
    public bool IsQuickRealOpen { get => _isQuickRealOpen; set => SetProperty(ref _isQuickRealOpen, value); }
    public string QuickRealTitle { get => _quickRealTitle; set => SetProperty(ref _quickRealTitle, value); }
    public string QuickRealBankName { get => _quickRealBankName; set => SetProperty(ref _quickRealBankName, value); }
    public string QuickRealAccountNumber { get => _quickRealAccountNumber; set => SetProperty(ref _quickRealAccountNumber, value); }

    public async Task LoadAsync()
    {
        await _loadGate.WaitAsync();
        try
        {
            await LoadRealAccountsAsync();
            await LoadPageAsync();
        }
        finally
        {
            _loadGate.Release();
        }
    }

    private async Task LoadRealAccountsAsync()
    {
        var real = await _realAccountService.SearchAsync(isActive: true);
        ActiveRealAccounts.Clear();
        foreach (var r in real) ActiveRealAccounts.Add(r);
        SelectedRealAccount ??= ActiveRealAccounts.FirstOrDefault();
        OnPropertyChanged(nameof(HasNoRealAccounts));
    }

    private async Task LoadPageAsync()
    {
        IsLoading = true;
        try
        {
            var result = await _queryService.QueryPartiesAsync(BuildQueryRequest());
            Members.Clear();
            foreach (var item in result.Items) Members.Add(item);

            Pagination.UpdateFromResult(result);
            TotalSavingsSum = result.Aggregates.GetValueOrDefault("TotalSavingsBalance", 0m);
            TotalLoansRemainingSum = result.Aggregates.GetValueOrDefault("ActiveLoansRemaining", 0m);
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

    private async Task ApplySortAsync(SortRequestArgs? args)
    {
        if (args == null) return;
        _currentSort = new SortDescriptor { FieldName = args.FieldName, Direction = args.Direction };
        Pagination.ResetToFirstPage();
        await LoadPageAsync();
    }

    private void OpenNewMemberDrawer()
    {
        _drawerMode = 1;
        OnPropertyChanged(nameof(IsDetailDrawerMode));
        OnPropertyChanged(nameof(IsFormDrawerMode));

        IsEditingExisting = false;
        _editingPartyId = null;
        IsIndividualMode = true;
        FirstName = string.Empty;
        LastName = string.Empty;
        FatherName = string.Empty;
        LegalName = string.Empty;
        TradeName = string.Empty;
        RegistrationNumber = string.Empty;
        NationalOrTaxId = string.Empty;
        PhoneNumber = string.Empty;
        Email = string.Empty;
        Address = string.Empty;
        BankCardOrIban = string.Empty;
        MembershipDatePersian = PersianDateHelper.ToPersianDate(DateTime.Now);

        DrawerTitle = "ثبت عضو جدید در صندوق";
        DrawerSubtitle = "تکمیل مشخصات حقیقی یا حقوقی و افتتاح حساب پس‌انداز";
        IsDrawerOpen = true;
    }

    private void OpenEditMemberDrawer(PartySummaryDto? party)
    {
        if (party == null) return;
        _drawerMode = 1;
        OnPropertyChanged(nameof(IsDetailDrawerMode));
        OnPropertyChanged(nameof(IsFormDrawerMode));

        IsEditingExisting = true;
        _editingPartyId = party.PartyId;
        IsIndividualMode = party.PartyType == PartyType.Individual;

        if (party.PartyType == PartyType.Individual)
        {
            FirstName = party.FirstName ?? string.Empty;
            LastName = party.LastName ?? string.Empty;
            FatherName = party.FatherName ?? string.Empty;
            LegalName = string.Empty;
            TradeName = string.Empty;
            RegistrationNumber = string.Empty;
        }
        else
        {
            LegalName = party.LegalName ?? party.DisplayName;
            TradeName = party.TradeName ?? string.Empty;
            RegistrationNumber = party.RegistrationNumber ?? string.Empty;
            FirstName = string.Empty;
            LastName = string.Empty;
            FatherName = string.Empty;
        }

        NationalOrTaxId = party.NationalOrTaxId ?? string.Empty;
        PhoneNumber = party.PhoneNumber ?? string.Empty;
        Email = party.Email ?? string.Empty;
        Address = party.Address ?? string.Empty;
        BankCardOrIban = party.ExternalBankCardOrIban ?? string.Empty;
        MembershipDatePersian = PersianDateHelper.ToPersianDate(party.MembershipDateUtc);

        DrawerTitle = $"ویرایش اطلاعات عضو — {party.MemberCode}";
        DrawerSubtitle = party.DisplayName;
        IsDrawerOpen = true;
    }

    private async Task OpenMemberDetailDrawerAsync(PartySummaryDto? party)
    {
        if (party == null) return;
        SelectedParty = party;
        _drawerMode = 0;
        OnPropertyChanged(nameof(IsDetailDrawerMode));
        OnPropertyChanged(nameof(IsFormDrawerMode));

        DrawerTitle = $"پرونده مالی عضو — {party.MemberCode}";
        DrawerSubtitle = $"{party.DisplayName} ({party.PartyTypeDisplay})";
        IsNewVirtualAccountOpen = false;
        NewVirtualAccountTitle = $"پس‌انداز {party.DisplayName}";
        OperationAmountText = string.Empty;
        OperationDatePersian = PersianDateHelper.ToPersianDate(DateTime.Now, includeTime: true);
        TrackingCode = string.Empty;
        OperationDescription = string.Empty;

        await LoadRealAccountsAsync();
        IsQuickRealOpen = HasNoRealAccounts;
        await LoadMemberAccountsAsync(party.PartyId);
        IsDrawerOpen = true;
    }

    private async Task LoadMemberAccountsAsync(Guid partyId)
    {
        var accounts = await _virtualAccountService.SearchAsync(ownerPartyId: partyId, isActive: null);
        MemberAccounts.Clear();
        foreach (var a in accounts) MemberAccounts.Add(a);
        _selectedMemberAccount = MemberAccounts.FirstOrDefault();
        OnPropertyChanged(nameof(SelectedMemberAccount));
        await LoadAccountLedgerAsync();
    }

    private async Task LoadAccountLedgerSafelyAsync()
    {
        await _loadGate.WaitAsync();
        try
        {
            await LoadAccountLedgerAsync();
        }
        catch (Exception ex)
        {
            App.LogException("LoadAccountLedgerSafelyAsync", ex);
            _notification.ShowError($"خطا در بارگذاری گردش حساب: {ex.InnerException?.Message ?? ex.Message}");
        }
        finally
        {
            _loadGate.Release();
        }
    }

    private async Task LoadAccountLedgerAsync()
    {
        AccountLedger.Clear();
        if (SelectedMemberAccount is null) return;

        var paged = await _queryService.QueryVirtualLedgerAsync(
            new QueryRequest { PageNumber = 1, PageSize = 30 },
            virtualAccountId: SelectedMemberAccount.Id);

        foreach (var entry in paged.Items)
            AccountLedger.Add(entry);
    }

    private async Task SaveMemberAsync()
    {
        if (!PersianDateHelper.TryParseFlexibleDateToUtc(MembershipDatePersian, endOfDay: false, out var membershipStartUtc))
        {
            _notification.ShowWarning("تاریخ عضویت نامعتبر است (مثال: 1405/09/26).");
            return;
        }
        var membershipLocalDate = membershipStartUtc.ToLocalTime().Date;
        var membershipDateUtc = membershipLocalDate == DateTime.Now.Date && !IsEditingExisting
            ? DateTime.UtcNow
            : DateTime.SpecifyKind(membershipLocalDate.AddHours(12), DateTimeKind.Local).ToUniversalTime();

        AccountParty saved;
        if (!IsEditingExisting)
        {
            if (IsIndividualMode)
            {
                saved = await _partyService.CreateIndividualAsync(new IndividualProfile
                {
                    FirstName = FirstName,
                    LastName = LastName,
                    FatherName = FatherName,
                    NationalId = NationalOrTaxId,
                    PhoneNumber = PhoneNumber,
                    Email = Email,
                    Address = Address,
                    ExternalBankCardOrIban = BankCardOrIban
                }, membershipDateUtc: membershipDateUtc);

                await _virtualAccountService.CreateAsync(new VirtualAccount
                {
                    Title = $"پس‌انداز {FirstName.Trim()} {LastName.Trim()}",
                    AccountType = VirtualAccountType.MemberPersonalBalance,
                    OwnerPartyId = saved.Id
                });
            }
            else
            {
                saved = await _partyService.CreateOrganizationAsync(new OrganizationProfile
                {
                    LegalName = LegalName,
                    TradeName = TradeName,
                    RegistrationNumber = RegistrationNumber,
                    TaxId = NationalOrTaxId,
                    PhoneNumber = PhoneNumber,
                    Email = Email,
                    Address = Address,
                    ExternalBankCardOrIban = BankCardOrIban
                }, membershipDateUtc: membershipDateUtc);

                await _virtualAccountService.CreateAsync(new VirtualAccount
                {
                    Title = $"حساب {LegalName.Trim()}",
                    AccountType = VirtualAccountType.MemberPersonalBalance,
                    OwnerPartyId = saved.Id
                });
            }

            _notification.ShowSuccess("عضو جدید و حساب پس‌انداز آن با موفقیت ثبت شد.");
            _ = SendSmsSafeAsync(new SmsEventNotificationRequest
            {
                EventType = SmsEventType.MemberCreated,
                RecipientPartyId = saved.Id,
                FundName = _fundContext.FundName,
                EventDateUtc = membershipDateUtc
            });
        }
        else if (_editingPartyId.HasValue)
        {
            if (IsIndividualMode)
            {
                await _partyService.UpdateIndividualAsync(_editingPartyId.Value, new IndividualProfile
                {
                    FirstName = FirstName,
                    LastName = LastName,
                    FatherName = FatherName,
                    NationalId = NationalOrTaxId,
                    PhoneNumber = PhoneNumber,
                    Email = Email,
                    Address = Address,
                    ExternalBankCardOrIban = BankCardOrIban
                }, membershipDateUtc: membershipDateUtc);
            }
            else
            {
                await _partyService.UpdateOrganizationAsync(_editingPartyId.Value, new OrganizationProfile
                {
                    LegalName = LegalName,
                    TradeName = TradeName,
                    RegistrationNumber = RegistrationNumber,
                    TaxId = NationalOrTaxId,
                    PhoneNumber = PhoneNumber,
                    Email = Email,
                    Address = Address,
                    ExternalBankCardOrIban = BankCardOrIban
                }, membershipDateUtc: membershipDateUtc);
            }

            _notification.ShowSuccess("اطلاعات عضو با موفقیت بروزرسانی شد.");
        }

        IsDrawerOpen = false;
        await LoadPageAsync();
    }

    private async Task TogglePartyActiveAsync()
    {
        if (SelectedParty == null) return;
        var next = !SelectedParty.IsActive;
        await _partyService.SetActiveStatusAsync(SelectedParty.PartyId, next);
        _notification.ShowSuccess(next ? "عضو فعال شد." : "عضو غیرفعال شد.");
        await LoadPageAsync();
        SelectedParty = Members.FirstOrDefault(m => m.PartyId == SelectedParty.PartyId);
    }

    private async Task OpenSavingsAccountAsync()
    {
        if (SelectedParty == null) return;
        if (string.IsNullOrWhiteSpace(NewVirtualAccountTitle))
        {
            _notification.ShowWarning("عنوان حساب مجازی را وارد کنید.");
            return;
        }

        await _virtualAccountService.CreateAsync(new VirtualAccount
        {
            Title = NewVirtualAccountTitle.Trim(),
            AccountType = NewVirtualAccountType.AccountType,
            OwnerPartyId = SelectedParty.PartyId
        });

        IsNewVirtualAccountOpen = false;
        _notification.ShowSuccess("حساب مجازی جدید برای عضو افتتاح شد.");
        await LoadMemberAccountsAsync(SelectedParty.PartyId);
    }

    private async Task CreateQuickRealAsync()
    {
        if (string.IsNullOrWhiteSpace(QuickRealTitle))
        {
            _notification.ShowWarning("عنوان حساب واقعی (بانکی یا صندوق نقدی) را وارد کنید.");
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
        IsQuickRealOpen = false;

        await LoadRealAccountsAsync();
        SelectedRealAccount = ActiveRealAccounts.FirstOrDefault(r => r.Id == created.Id) ?? ActiveRealAccounts.FirstOrDefault();
        _notification.ShowSuccess($"حساب واقعی «{created.Title}» ایجاد و انتخاب شد.");
    }

    private async Task SubmitDepositOrWithdrawAsync()
    {
        if (SelectedParty == null || SelectedMemberAccount == null || SelectedRealAccount == null)
        {
            _notification.ShowWarning("حساب بانکی صندوق و حساب پس‌انداز عضو را انتخاب کنید.");
            return;
        }

        if (!CurrencyFormatHelper.TryParseAmount(OperationAmountText, out var amount) || amount <= 0m)
        {
            _notification.ShowWarning("مبلغ عملیات باید عددی بزرگ‌تر از صفر باشد.");
            return;
        }

        if (!PersianDateHelper.TryParseFlexibleDateTimeToUtc(OperationDatePersian, out var hasExplicitTime, out var occurredStartUtc))
        {
            _notification.ShowWarning("تاریخ و ساعت عملیات نامعتبر است (مثال: 1405/09/26 14:30).");
            return;
        }
        var occurredLocalDate = occurredStartUtc.ToLocalTime().Date;
        var occurredUtc = hasExplicitTime
            ? occurredStartUtc
            : occurredLocalDate == DateTime.Now.Date
                ? DateTime.UtcNow
                : DateTime.SpecifyKind(occurredLocalDate.AddHours(12), DateTimeKind.Local).ToUniversalTime();

        var fundParty = await _fundContext.GetOrCreateFundPartyAsync();
        if (fundParty.Id == SelectedParty.PartyId)
        {
            _notification.ShowWarning("برای واریز/برداشت عضو، طرف حساب غیر از خود صندوق انتخاب شود.");
            return;
        }

        var targetPartyId = SelectedParty.PartyId;
        var targetAccountId = SelectedMemberAccount.Id;
        var targetAccountTitle = SelectedMemberAccount.Title;
        var isDeposit = IsDepositOperation;
        var trackingSnapshot = TrackingCode;
        string txDescription;
        Guid? recordedTxId = null;

        if (isDeposit)
        {
            txDescription = string.IsNullOrWhiteSpace(OperationDescription)
                ? $"واریز به پس‌انداز ({targetAccountTitle})"
                : OperationDescription.Trim();
            var tx = new Transaction
            {
                Amount = amount,
                SourcePartyId = targetPartyId,
                DestinationPartyId = fundParty.Id,
                DestinationRealAccountId = SelectedRealAccount.Id,
                PaymentMethod = SelectedPaymentMethod,
                TrackingCode = trackingSnapshot,
                Description = txDescription,
                OccurredAtUtc = occurredUtc
            };

            var recorded = await _transactionService.RecordInboundAndAllocateAsync(
                tx,
                targetAccountId,
                allocationAmount: amount,
                allocationDescription: tx.Description);
            recordedTxId = recorded.Id;

            _notification.ShowSuccess($"مبلغ {CurrencyFormatHelper.FormatRial(amount, true)} به حساب عضو واریز و تخصیص یافت.");
        }
        else
        {
            txDescription = string.IsNullOrWhiteSpace(OperationDescription)
                ? $"برداشت از پس‌انداز ({targetAccountTitle})"
                : OperationDescription.Trim();
            var tx = new Transaction
            {
                Amount = amount,
                SourcePartyId = fundParty.Id,
                DestinationPartyId = targetPartyId,
                SourceRealAccountId = SelectedRealAccount.Id,
                PaymentMethod = SelectedPaymentMethod,
                TrackingCode = trackingSnapshot,
                Description = txDescription,
                OccurredAtUtc = occurredUtc
            };

            var recorded = await _transactionService.RecordOutboundAsync(tx, targetAccountId);
            recordedTxId = recorded.Id;
            _notification.ShowSuccess($"برداشت به مبلغ {CurrencyFormatHelper.FormatRial(amount, true)} ثبت شد.");
        }

        OperationAmountText = string.Empty;
        TrackingCode = string.Empty;
        OperationDescription = string.Empty;

        await LoadRealAccountsAsync();
        await LoadMemberAccountsAsync(targetPartyId);
        var updatedBalance = MemberAccounts.FirstOrDefault(a => a.Id == targetAccountId)?.Balance;
        await LoadPageAsync();

        _ = SendSmsSafeAsync(new SmsEventNotificationRequest
        {
            EventType = isDeposit ? SmsEventType.Deposit : SmsEventType.Withdrawal,
            RecipientPartyId = targetPartyId,
            FundName = _fundContext.FundName,
            Amount = amount,
            Balance = updatedBalance,
            Title = targetAccountTitle,
            EventDateUtc = occurredUtc,
            TrackingCode = trackingSnapshot,
            Description = txDescription,
            RelatedTransactionId = recordedTxId
        });
    }

    private async Task ExportAsync(bool allFiltered, bool isXlsx)
    {
        var rows = allFiltered
            ? await _queryService.ExportPartiesAsync(BuildQueryRequest())
            : Members.ToList();

        var scopeLabel = allFiltered ? "تمام نتایج فیلترشده از بک‌اند" : $"صفحه {Pagination.PageNumber} از {Pagination.TotalPages}";
        var ext = isXlsx ? ".xlsx" : ".csv";
        var filter = isXlsx ? "فایل اکسل (*.xlsx)|*.xlsx" : "فایل متنی فارسی (*.csv)|*.csv";
        var path = ExportDialogHelper.PromptSavePath($"گزارش_اعضا_{DateTime.Now:yyyyMMdd_HHmm}", ext, filter);
        if (string.IsNullOrWhiteSpace(path)) return;

        var columns = GetExportColumns();
        var options = new ReportExportOptions("گزارش اعضا و مانده پس‌انداز صندوق", scopeLabel, FilterBar.GetActiveSummaries());

        if (isXlsx) _exportService.ExportXlsx(path, rows, columns, options);
        else _exportService.ExportCsv(path, rows, columns, options);

        _notification.ShowSuccess($"گزارش با موفقیت در مسیر زیر ذخیره شد:\n{path}");
    }

    private async Task PrintFilteredAsync()
    {
        var rows = await _queryService.ExportPartiesAsync(BuildQueryRequest());
        var options = new ReportExportOptions(
            "گزارش اعضا و حساب‌های پس‌انداز صندوق",
            "تمام نتایج فیلترشده از بک‌اند",
            FilterBar.GetActiveSummaries());
        _exportService.ShowPrintPreview(rows, GetExportColumns(), options);
    }

    private static IReadOnlyList<ExportColumn<PartySummaryDto>> GetExportColumns() => new[]
    {
        new ExportColumn<PartySummaryDto>("کد عضویت", x => x.MemberCode),
        new ExportColumn<PartySummaryDto>("نام و نام خانوادگی / عنوان قانونی", x => x.DisplayName),
        new ExportColumn<PartySummaryDto>("نام پدر", x => x.FatherName ?? "—"),
        new ExportColumn<PartySummaryDto>("نام تجاری / برند", x => x.TradeName ?? "—"),
        new ExportColumn<PartySummaryDto>("شماره ثبت", x => x.RegistrationNumber ?? "—"),
        new ExportColumn<PartySummaryDto>("نوع", x => x.PartyTypeDisplay),
        new ExportColumn<PartySummaryDto>("کد ملی / شناسه ملی", x => x.NationalOrTaxId ?? "—"),
        new ExportColumn<PartySummaryDto>("تلفن تماس", x => x.PhoneNumber ?? "—"),
        new ExportColumn<PartySummaryDto>("ایمیل", x => x.Email ?? "—"),
        new ExportColumn<PartySummaryDto>("آدرس", x => x.Address ?? "—"),
        new ExportColumn<PartySummaryDto>("شماره کارت / شبا", x => x.ExternalBankCardOrIban ?? "—"),
        new ExportColumn<PartySummaryDto>("تعداد وام فعال", x => x.ActiveLoanCount, IsNumeric: true),
        new ExportColumn<PartySummaryDto>("مانده پس‌انداز (ریال)", x => x.TotalSavingsBalance, IsNumeric: true, IncludeInSum: true),
        new ExportColumn<PartySummaryDto>("مانده بدهی وام (ریال)", x => x.ActiveLoansRemaining, IsNumeric: true, IncludeInSum: true),
        new ExportColumn<PartySummaryDto>("وضعیت", x => x.IsActive ? "فعال" : "غیرفعال"),
        new ExportColumn<PartySummaryDto>("تاریخ عضویت", x => PersianDateHelper.ToPersianDate(x.MembershipDateUtc)),
        new ExportColumn<PartySummaryDto>("تاریخ ثبت در سیستم", x => PersianDateHelper.ToPersianDate(x.CreatedAtUtc))
    };

    private static IReadOnlyList<FilterColumnDefinition> BuildFilterColumns() => new[]
    {
        new FilterColumnDefinition { FieldName = nameof(PartySummaryDto.MemberCode), DisplayLabel = "کد عضویت", DataType = FilterDataType.Text },
        new FilterColumnDefinition { FieldName = nameof(PartySummaryDto.DisplayName), DisplayLabel = "نام / عنوان عضو", DataType = FilterDataType.Text },
        new FilterColumnDefinition { FieldName = nameof(PartySummaryDto.FatherName), DisplayLabel = "نام پدر (حقیقی)", DataType = FilterDataType.Text },
        new FilterColumnDefinition { FieldName = nameof(PartySummaryDto.TradeName), DisplayLabel = "نام تجاری (حقوقی)", DataType = FilterDataType.Text },
        new FilterColumnDefinition { FieldName = nameof(PartySummaryDto.RegistrationNumber), DisplayLabel = "شماره ثبت (حقوقی)", DataType = FilterDataType.Text },
        new FilterColumnDefinition { FieldName = nameof(PartySummaryDto.NationalOrTaxId), DisplayLabel = "کد / شناسه ملی", DataType = FilterDataType.Text },
        new FilterColumnDefinition { FieldName = nameof(PartySummaryDto.PhoneNumber), DisplayLabel = "شماره تماس", DataType = FilterDataType.Text },
        new FilterColumnDefinition { FieldName = nameof(PartySummaryDto.Email), DisplayLabel = "ایمیل", DataType = FilterDataType.Text },
        new FilterColumnDefinition { FieldName = nameof(PartySummaryDto.Address), DisplayLabel = "آدرس", DataType = FilterDataType.Text },
        new FilterColumnDefinition { FieldName = nameof(PartySummaryDto.ExternalBankCardOrIban), DisplayLabel = "کارت / شبا", DataType = FilterDataType.Text },
        new FilterColumnDefinition
        {
            FieldName = nameof(PartySummaryDto.PartyType),
            DisplayLabel = "نوع شخصیت",
            DataType = FilterDataType.Selection,
            Choices = new[]
            {
                new FilterChoiceItem(PartyType.Individual.ToString(), "حقیقی"),
                new FilterChoiceItem(PartyType.Organization.ToString(), "حقوقی")
            }
        },
        new FilterColumnDefinition { FieldName = nameof(PartySummaryDto.TotalSavingsBalance), DisplayLabel = "مانده پس‌انداز (ریال)", DataType = FilterDataType.Numeric },
        new FilterColumnDefinition { FieldName = nameof(PartySummaryDto.ActiveLoansRemaining), DisplayLabel = "مانده بدهی وام (ریال)", DataType = FilterDataType.Numeric },
        new FilterColumnDefinition { FieldName = nameof(PartySummaryDto.ActiveLoanCount), DisplayLabel = "تعداد وام فعال", DataType = FilterDataType.Numeric },
        new FilterColumnDefinition { FieldName = nameof(PartySummaryDto.IsActive), DisplayLabel = "وضعیت فعال", DataType = FilterDataType.Boolean },
        new FilterColumnDefinition { FieldName = nameof(PartySummaryDto.MembershipDateUtc), DisplayLabel = "تاریخ عضویت", DataType = FilterDataType.Date },
        new FilterColumnDefinition { FieldName = nameof(PartySummaryDto.CreatedAtUtc), DisplayLabel = "تاریخ ثبت در سیستم", DataType = FilterDataType.Date }
    };

    private async Task SendSmsSafeAsync(SmsEventNotificationRequest request)
    {
        try
        {
            await _smsService.SendEventNotificationAsync(request);
        }
        catch (Exception ex)
        {
            App.LogException($"MembersAndAccountsViewModel.SendSmsSafeAsync({request.EventType})", ex);
        }
    }

    public void CloseDrawer() => IsDrawerOpen = false;
}
