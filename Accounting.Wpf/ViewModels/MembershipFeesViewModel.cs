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

public sealed class SelectableMemberItem : ObservableObject
{
    private readonly Action? _onSelectionChanged;
    private bool _isSelected;

    public SelectableMemberItem(
        AccountParty party,
        string displayName,
        string partyTypeDisplay,
        string? nationalOrTaxId,
        string? phoneNumber,
        Action? onSelectionChanged = null)
    {
        Party = party;
        DisplayName = displayName;
        PartyTypeDisplay = partyTypeDisplay;
        NationalOrTaxId = nationalOrTaxId;
        PhoneNumber = phoneNumber;
        _onSelectionChanged = onSelectionChanged;
    }

    public AccountParty Party { get; }
    public Guid PartyId => Party.Id;
    public string DisplayName { get; }
    public string PartyTypeDisplay { get; }
    public string? NationalOrTaxId { get; }
    public string? PhoneNumber { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value))
                _onSelectionChanged?.Invoke();
        }
    }

    public void SetSelectedSilent(bool selected)
    {
        SetProperty(ref _isSelected, selected, nameof(IsSelected));
    }
}

public sealed class MembershipFeesViewModel : ObservableObject, INavigableViewModel
{
    private static readonly string[] PersianMonthNames =
    {
        "فروردین", "اردیبهشت", "خرداد", "تیر", "مرداد", "شهریور",
        "مهر", "آبان", "آذر", "دی", "بهمن", "اسفند"
    };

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

    private readonly List<SelectableMemberItem> _allMemberItems = new();

    private SortDescriptor _currentSort = new()
    {
        FieldName = nameof(LoanOrInstallmentDto.ScheduledAtUtc),
        Direction = SortDirection.Descending
    };
    private LoanOrInstallmentDto? _selectedRow;
    private bool _isLoading;
    private decimal _totalExpectedSum;
    private decimal _totalSettledSum;
    private decimal _totalRemainingSum;

    // Side Drawer
    private bool _isDrawerOpen;
    private string _drawerTitle = string.Empty;
    private string? _drawerSubtitle;
    private int _drawerMode; // 0 = Inspect / Collect / Edit / Cancel, 1 = Batch/Selective Define

    // Batch / Selective Define Fields (Mode 1)
    private bool _assignToAllMembers = true;
    private string _memberPickerSearchText = string.Empty;
    private MembershipFeeType _feeType = MembershipFeeType.Monthly;
    private string _periodYearText = string.Empty;
    private string _periodMonthText = string.Empty;
    private string _periodTitle = string.Empty;
    private string _feeTitle = string.Empty;
    private string _amountText = string.Empty;
    private string _dueDatePersian = PersianDateHelper.ToPersianDate(DateTime.Now.AddDays(7));
    private bool _skipDuplicatePeriod = true;
    private string _feeNotes = string.Empty;
    private bool _isTitleManuallyEdited;
    private bool _isPeriodTitleManuallyEdited;

    // Collect / Edit Task inside Drawer (Mode 0)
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

    public MembershipFeesViewModel(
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
        MarkOverdueCommand = new AsyncRelayCommand(MarkOverdueAsync, onError: ex => _notification.ShowError(ex.Message));

        OpenDefineFeeDrawerCommand = new AsyncRelayCommand(OpenDefineFeeDrawerAsync, onError: ex => _notification.ShowError(ex.Message));
        OpenInspectDrawerCommand = new AsyncRelayCommand(p => OpenInspectDrawerAsync(p as LoanOrInstallmentDto ?? SelectedRow), onError: ex => _notification.ShowError(ex.Message));
        CloseDrawerCommand = new RelayCommand(CloseDrawer);

        SelectAllFilteredMembersCommand = new RelayCommand(SelectAllFilteredMembers);
        ClearAllMembersCommand = new RelayCommand(ClearAllMembers);
        DefineMembershipFeesCommand = new AsyncRelayCommand(DefineMembershipFeesAsync, onError: ex => _notification.ShowError(ex.Message));

        CollectFeeCommand = new AsyncRelayCommand(CollectFeeAsync, onError: ex => _notification.ShowError(ex.Message));
        UpdateFeeCommand = new AsyncRelayCommand(UpdateFeeAsync, onError: ex => _notification.ShowError(ex.Message));
        CancelFeeCommand = new AsyncRelayCommand(CancelFeeAsync, onError: ex => _notification.ShowError(ex.Message));

        ExportCurrentPageXlsxCommand = new AsyncRelayCommand(() => ExportAsync(allFiltered: false, isXlsx: true), onError: ex => _notification.ShowError(ex.Message));
        ExportAllFilteredXlsxCommand = new AsyncRelayCommand(() => ExportAsync(allFiltered: true, isXlsx: true), onError: ex => _notification.ShowError(ex.Message));
        ExportAllFilteredCsvCommand = new AsyncRelayCommand(() => ExportAsync(allFiltered: true, isXlsx: false), onError: ex => _notification.ShowError(ex.Message));
        PrintReportCommand = new AsyncRelayCommand(PrintFilteredAsync, onError: ex => _notification.ShowError(ex.Message));
    }

    public string SectionTitle => "مدیریت و تعریف حق عضویت اعضا";

    public AdvancedFilterViewModel FilterBar { get; }
    public PaginationViewModel Pagination { get; }

    public ObservableCollection<LoanOrInstallmentDto> Rows { get; } = new();
    public ObservableCollection<SelectableMemberItem> FilteredMemberSelections { get; } = new();
    public ObservableCollection<RealAccount> RealAccounts { get; } = new();
    public ObservableCollection<VirtualAccount> MemberSavingsAccounts { get; } = new();
    public IReadOnlyList<MembershipFeeType> MembershipFeeTypes { get; } = Enum.GetValues<MembershipFeeType>();
    public IReadOnlyList<PaymentMethodDisplay> PaymentMethods { get; } = Enum.GetValues<PaymentMethodDisplay>();

    public ICommand RefreshCommand { get; }
    public ICommand SortCommand { get; }
    public ICommand MarkOverdueCommand { get; }
    public ICommand OpenDefineFeeDrawerCommand { get; }
    public ICommand OpenInspectDrawerCommand { get; }
    public ICommand CloseDrawerCommand { get; }
    public ICommand SelectAllFilteredMembersCommand { get; }
    public ICommand ClearAllMembersCommand { get; }
    public ICommand DefineMembershipFeesCommand { get; }
    public ICommand CollectFeeCommand { get; }
    public ICommand UpdateFeeCommand { get; }
    public ICommand CancelFeeCommand { get; }
    public ICommand ExportCurrentPageXlsxCommand { get; }
    public ICommand ExportAllFilteredXlsxCommand { get; }
    public ICommand ExportAllFilteredCsvCommand { get; }
    public ICommand PrintReportCommand { get; }

    public bool IsLoading { get => _isLoading; private set => SetProperty(ref _isLoading, value); }
    public decimal TotalExpectedSum { get => _totalExpectedSum; private set => SetProperty(ref _totalExpectedSum, value); }
    public decimal TotalSettledSum { get => _totalSettledSum; private set => SetProperty(ref _totalSettledSum, value); }
    public decimal TotalRemainingSum { get => _totalRemainingSum; private set => SetProperty(ref _totalRemainingSum, value); }

    public LoanOrInstallmentDto? SelectedRow
    {
        get => _selectedRow;
        set => SetProperty(ref _selectedRow, value);
    }

    public bool IsDrawerOpen { get => _isDrawerOpen; set => SetProperty(ref _isDrawerOpen, value); }
    public string DrawerTitle { get => _drawerTitle; set => SetProperty(ref _drawerTitle, value); }
    public string? DrawerSubtitle { get => _drawerSubtitle; set => SetProperty(ref _drawerSubtitle, value); }
    public bool IsInspectDrawerMode => _drawerMode == 0;
    public bool IsDefineFeeDrawerMode => _drawerMode == 1;

    public bool IsInspectingPayableFee => SelectedRow is not null
                                          && SelectedRow.Status is not (TaskExecutionStatus.Completed or TaskExecutionStatus.Cancelled);

    // Audience Scope & Selection Properties
    public bool AssignToAllMembers
    {
        get => _assignToAllMembers;
        set
        {
            if (SetProperty(ref _assignToAllMembers, value))
            {
                OnPropertyChanged(nameof(AssignToSelectedMembers));
                NotifyAudienceSummaryChanged();
            }
        }
    }

    public bool AssignToSelectedMembers
    {
        get => !_assignToAllMembers;
        set
        {
            if (value) AssignToAllMembers = false;
        }
    }

    public string MemberPickerSearchText
    {
        get => _memberPickerSearchText;
        set
        {
            if (SetProperty(ref _memberPickerSearchText, value))
                ApplyMemberPickerFilter();
        }
    }

    public int TotalActiveMembersCount => _allMemberItems.Count;
    public int SelectedMembersCount => _allMemberItems.Count(m => m.IsSelected);
    public int EffectiveTargetMembersCount => AssignToAllMembers ? TotalActiveMembersCount : SelectedMembersCount;
    public bool HasFilteredMemberSelections => FilteredMemberSelections.Count > 0;

    public decimal ParsedSingleFeeAmount =>
        CurrencyFormatHelper.TryParseAmount(AmountText, out var val) && val > 0m ? val : 0m;

    public decimal EstimatedTotalBatchAmount => ParsedSingleFeeAmount * EffectiveTargetMembersCount;

    public MembershipFeeType FeeType
    {
        get => _feeType;
        set
        {
            if (SetProperty(ref _feeType, value))
            {
                OnPropertyChanged(nameof(IsMonthlyFeeType));
                SyncAutoTitles();
            }
        }
    }

    public bool IsMonthlyFeeType => FeeType == MembershipFeeType.Monthly;

    public string PeriodYearText
    {
        get => _periodYearText;
        set
        {
            if (SetProperty(ref _periodYearText, value))
                SyncAutoPeriodAndTitle();
        }
    }

    public string PeriodMonthText
    {
        get => _periodMonthText;
        set
        {
            if (SetProperty(ref _periodMonthText, value))
                SyncAutoPeriodAndTitle();
        }
    }

    public string PeriodTitle
    {
        get => _periodTitle;
        set
        {
            if (SetProperty(ref _periodTitle, value))
            {
                _isPeriodTitleManuallyEdited = !string.IsNullOrWhiteSpace(value)
                    && !string.Equals(value, BuildSuggestedPeriodTitle(), StringComparison.Ordinal);
                SyncAutoTitles();
            }
        }
    }

    public string FeeTitle
    {
        get => _feeTitle;
        set
        {
            if (SetProperty(ref _feeTitle, value))
            {
                _isTitleManuallyEdited = !string.IsNullOrWhiteSpace(value)
                    && !string.Equals(value, BuildSuggestedFeeTitle(), StringComparison.Ordinal);
            }
        }
    }

    public string AmountText
    {
        get => _amountText;
        set
        {
            if (SetProperty(ref _amountText, value))
                NotifyAudienceSummaryChanged();
        }
    }

    public string DueDatePersian { get => _dueDatePersian; set => SetProperty(ref _dueDatePersian, value); }
    public bool SkipDuplicatePeriod { get => _skipDuplicatePeriod; set => SetProperty(ref _skipDuplicatePeriod, value); }
    public string FeeNotes { get => _feeNotes; set => SetProperty(ref _feeNotes, value); }

    // Collect / Edit Fee Fields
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

    public async Task LoadAsync()
    {
        await LoadLookupsAsync();
        await LoadPageAsync();
    }

    private async Task LoadLookupsAsync()
    {
        var fund = await _fundContext.GetOrCreateFundPartyAsync();
        var parties = await _partyService.SearchAsync(isActive: true);

        var previouslySelected = _allMemberItems
            .Where(m => m.IsSelected)
            .Select(m => m.PartyId)
            .ToHashSet();

        _allMemberItems.Clear();
        foreach (var p in parties.Where(x => x.Id != fund.Id))
        {
            var displayName = AccountingQueryService.ResolvePartyName(p);
            var typeDisplay = p.PartyType == PartyType.Individual ? "حقیقی" : "حقوقی";
            var nationalId = p.PartyType == PartyType.Individual ? p.Individual?.NationalId : p.Organization?.TaxId;
            var phone = p.PartyType == PartyType.Individual ? p.Individual?.PhoneNumber : p.Organization?.PhoneNumber;

            var item = new SelectableMemberItem(
                p,
                displayName,
                typeDisplay,
                nationalId,
                phone,
                NotifyAudienceSummaryChanged);

            if (previouslySelected.Contains(p.Id))
                item.SetSelectedSilent(true);

            _allMemberItems.Add(item);
        }

        ApplyMemberPickerFilter();
        NotifyAudienceSummaryChanged();

        var reals = await _realAccountService.SearchAsync(isActive: true);
        RealAccounts.Clear();
        foreach (var r in reals) RealAccounts.Add(r);
        CollectRealAccount ??= RealAccounts.FirstOrDefault();

        await _virtualAccountService.GetOrCreateSingletonAsync(VirtualAccountType.MembershipFees);
    }

    private async Task LoadPageAsync()
    {
        IsLoading = true;
        try
        {
            var result = await _queryService.QueryScheduledTasksAsync(BuildQueryRequest(), ScheduledTaskType.MembershipFee);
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
            ? $"{count} مورد سررسیدگذشته به وضعیت «معوق» بروزرسانی شد."
            : "مورد معوق جدیدی یافت نشد.");
    }

    private async Task OpenDefineFeeDrawerAsync()
    {
        await LoadLookupsAsync();
        _drawerMode = 1;
        OnPropertyChanged(nameof(IsInspectDrawerMode));
        OnPropertyChanged(nameof(IsDefineFeeDrawerMode));

        var pc = new PersianCalendar();
        var nowLocal = DateTime.Now;
        var currentYear = pc.GetYear(nowLocal);
        var currentMonth = pc.GetMonth(nowLocal);

        _isTitleManuallyEdited = false;
        _isPeriodTitleManuallyEdited = false;
        _assignToAllMembers = true;
        _memberPickerSearchText = string.Empty;
        OnPropertyChanged(nameof(AssignToAllMembers));
        OnPropertyChanged(nameof(AssignToSelectedMembers));
        OnPropertyChanged(nameof(MemberPickerSearchText));
        ApplyMemberPickerFilter();

        _feeType = MembershipFeeType.Monthly;
        _periodYearText = currentYear.ToString(CultureInfo.InvariantCulture);
        _periodMonthText = currentMonth.ToString(CultureInfo.InvariantCulture);
        OnPropertyChanged(nameof(FeeType));
        OnPropertyChanged(nameof(IsMonthlyFeeType));
        OnPropertyChanged(nameof(PeriodYearText));
        OnPropertyChanged(nameof(PeriodMonthText));

        _periodTitle = BuildSuggestedPeriodTitle();
        _feeTitle = BuildSuggestedFeeTitle();
        OnPropertyChanged(nameof(PeriodTitle));
        OnPropertyChanged(nameof(FeeTitle));

        AmountText = string.Empty;
        DueDatePersian = PersianDateHelper.ToPersianDate(nowLocal.AddDays(7));
        SkipDuplicatePeriod = true;
        FeeNotes = string.Empty;

        NotifyAudienceSummaryChanged();

        DrawerTitle = "تعریف حق عضویت برای اعضا";
        DrawerSubtitle = "ثبت حق عضویت برای تمام اعضای فعال صندوق یا اعضای انتخابی به صورت یکجا";
        IsDrawerOpen = true;
    }

    private async Task OpenInspectDrawerAsync(LoanOrInstallmentDto? row)
    {
        if (row == null) return;
        SelectedRow = row;
        _drawerMode = 0;
        OnPropertyChanged(nameof(IsInspectDrawerMode));
        OnPropertyChanged(nameof(IsDefineFeeDrawerMode));
        OnPropertyChanged(nameof(IsInspectingPayableFee));

        DrawerTitle = $"جزئیات حق عضویت — {row.DocumentCode}";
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

        MemberSavingsAccounts.Clear();
        var memberAccounts = await _virtualAccountService.SearchAsync(
            ownerPartyId: row.AssigneePartyId,
            isActive: true);
        foreach (var acc in memberAccounts) MemberSavingsAccounts.Add(acc);
        CollectMemberSavingsAccount = MemberSavingsAccounts.FirstOrDefault();

        IsDrawerOpen = true;
    }

    private void ApplyMemberPickerFilter()
    {
        var term = NormalizeDigits(MemberPickerSearchText.Trim());
        FilteredMemberSelections.Clear();

        foreach (var m in _allMemberItems)
        {
            if (string.IsNullOrEmpty(term)
                || NormalizeDigits(m.DisplayName).Contains(term, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrEmpty(m.NationalOrTaxId) && NormalizeDigits(m.NationalOrTaxId).Contains(term, StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrEmpty(m.PhoneNumber) && NormalizeDigits(m.PhoneNumber).Contains(term, StringComparison.OrdinalIgnoreCase)))
            {
                FilteredMemberSelections.Add(m);
            }
        }
        OnPropertyChanged(nameof(HasFilteredMemberSelections));
    }

    private void SelectAllFilteredMembers()
    {
        foreach (var m in FilteredMemberSelections)
            m.SetSelectedSilent(true);
        NotifyAudienceSummaryChanged();
    }

    private void ClearAllMembers()
    {
        foreach (var m in _allMemberItems)
            m.SetSelectedSilent(false);
        NotifyAudienceSummaryChanged();
    }

    private void NotifyAudienceSummaryChanged()
    {
        OnPropertyChanged(nameof(TotalActiveMembersCount));
        OnPropertyChanged(nameof(SelectedMembersCount));
        OnPropertyChanged(nameof(EffectiveTargetMembersCount));
        OnPropertyChanged(nameof(ParsedSingleFeeAmount));
        OnPropertyChanged(nameof(EstimatedTotalBatchAmount));
    }

    private void SyncAutoPeriodAndTitle()
    {
        if (!_isPeriodTitleManuallyEdited)
        {
            _periodTitle = BuildSuggestedPeriodTitle();
            OnPropertyChanged(nameof(PeriodTitle));
        }
        SyncAutoTitles();
    }

    private void SyncAutoTitles()
    {
        if (!_isTitleManuallyEdited)
        {
            _feeTitle = BuildSuggestedFeeTitle();
            OnPropertyChanged(nameof(FeeTitle));
        }
    }

    private string BuildSuggestedPeriodTitle()
    {
        var yearPart = NormalizeDigits(PeriodYearText.Trim());
        if (FeeType == MembershipFeeType.Monthly
            && int.TryParse(NormalizeDigits(PeriodMonthText.Trim()), out var month)
            && month is >= 1 and <= 12)
        {
            var monthName = PersianMonthNames[month - 1];
            return string.IsNullOrWhiteSpace(yearPart) ? monthName : $"{monthName} {yearPart}";
        }

        return yearPart;
    }

    private string BuildSuggestedFeeTitle()
    {
        var typePrefix = FeeType switch
        {
            MembershipFeeType.Monthly => "حق عضویت ماهانه",
            MembershipFeeType.Annual => "حق عضویت سالانه",
            MembershipFeeType.Registration => "حق عضویت ورود / ثبت‌نام",
            MembershipFeeType.SpecialContribution => "مشارکت ویژه اعضا",
            _ => "حق عضویت"
        };

        var pTitle = PeriodTitle.Trim();
        return string.IsNullOrWhiteSpace(pTitle) ? typePrefix : $"{typePrefix} — {pTitle}";
    }

    private async Task DefineMembershipFeesAsync()
    {
        if (_allMemberItems.Count == 0)
        {
            _notification.ShowWarning("هیچ عضو فعالی در صندوق ثبت نشده است؛ ابتدا از بخش «اعضا و سپرده‌ها» عضو تعریف کنید.");
            return;
        }

        var targetIds = AssignToAllMembers
            ? _allMemberItems.Select(m => m.PartyId).ToList()
            : _allMemberItems.Where(m => m.IsSelected).Select(m => m.PartyId).ToList();

        if (targetIds.Count == 0)
        {
            _notification.ShowWarning("حداقل یک عضو را از فهرست اعضا انتخاب کنید.");
            return;
        }

        if (string.IsNullOrWhiteSpace(FeeTitle))
        {
            _notification.ShowWarning("عنوان حق عضویت الزامی است.");
            return;
        }

        if (!CurrencyFormatHelper.TryParseAmount(AmountText, out var amount) || amount <= 0m)
        {
            _notification.ShowWarning("مبلغ حق عضویت باید عددی بزرگ‌تر از صفر باشد.");
            return;
        }

        if (!PersianDateHelper.TryParseFlexibleDateToUtc(DueDatePersian, endOfDay: false, out var dueStartUtc))
        {
            _notification.ShowWarning("فرمت تاریخ سررسید معتبر نیست (مثال: 1405/10/15).");
            return;
        }

        var localDate = dueStartUtc.ToLocalTime().Date;
        var dueUtc = new DateTime(localDate.Year, localDate.Month, localDate.Day, 12, 0, 0, DateTimeKind.Utc);

        int? periodYear = null;
        if (!string.IsNullOrWhiteSpace(PeriodYearText))
        {
            if (!int.TryParse(NormalizeDigits(PeriodYearText.Trim()), out var yr) || yr < 1300 || yr > 1500)
            {
                _notification.ShowWarning("سال دوره حق عضویت معتبر نیست (مثلاً ۱۴۰۵).");
                return;
            }
            periodYear = yr;
        }

        int? periodMonth = null;
        if (IsMonthlyFeeType && !string.IsNullOrWhiteSpace(PeriodMonthText))
        {
            if (!int.TryParse(NormalizeDigits(PeriodMonthText.Trim()), out var mo) || mo < 1 || mo > 12)
            {
                _notification.ShowWarning("ماه دوره حق عضویت باید عددی بین ۱ تا ۱۲ باشد.");
                return;
            }
            periodMonth = mo;
        }

        var batchRequest = new MembershipFeeBatchRequest(
            TargetPartyIds: targetIds,
            Title: FeeTitle.Trim(),
            FeeType: FeeType,
            Amount: amount,
            DueDateUtc: dueUtc,
            PeriodYear: periodYear,
            PeriodMonth: periodMonth,
            PeriodTitle: string.IsNullOrWhiteSpace(PeriodTitle) ? null : PeriodTitle.Trim(),
            Notes: FeeNotes,
            SkipDuplicatePeriod: SkipDuplicatePeriod,
            CreationSource: AssignToAllMembers ? TaskCreationSource.UpfrontBatch : TaskCreationSource.ManualByAdmin);

        var result = await _taskService.CreateMembershipFeesBatchAsync(batchRequest);

        IsDrawerOpen = false;
        await LoadAsync();

        if (result.CreatedCount == 0 && result.SkippedCount > 0)
        {
            _notification.ShowWarning($"برای تمام {result.SkippedCount} عضو انتخاب‌شده، حق عضویت مشابه در این دوره قبلاً ثبت شده است.");
            return;
        }

        var message = $"حق عضویت برای {result.CreatedCount} عضو با موفقیت تعریف شد.";
        if (result.SkippedCount > 0)
            message += $" ({result.SkippedCount} عضو به دلیل ثبت قبلی در این دوره رد شدند.)";

        _notification.ShowSuccess(message);

        if (result.CreatedTasks.Count > 0)
        {
            _ = SendBatchMembershipFeeSmsAsync(result.CreatedTasks);
        }
    }

    private async Task CollectFeeAsync()
    {
        var targetRow = SelectedRow;
        if (targetRow == null) return;
        if (!CurrencyFormatHelper.TryParseAmount(CollectAmountText, out var amount) || amount <= 0m)
        {
            _notification.ShowWarning("مبلغ وصول حق عضویت باید بزرگ‌تر از صفر باشد.");
            return;
        }

        var membershipFeesPool = await _virtualAccountService.GetOrCreateSingletonAsync(VirtualAccountType.MembershipFees);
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
                _notification.ShowWarning("این عضو حساب پس‌انداز فعالی برای کسر حق عضویت ندارد.");
                return;
            }

            if (amount > targetRow.RemainingAmount)
            {
                _notification.ShowWarning($"مبلغ کسر از پس‌انداز نمی‌تواند از مانده حق عضویت ({CurrencyFormatHelper.FormatRial(targetRow.RemainingAmount, true)}) بیشتر باشد.");
                return;
            }

            txDescription = string.IsNullOrWhiteSpace(CollectDescription)
                ? $"پرداخت {targetRow.Title} از پس‌انداز"
                : CollectDescription.Trim();

            await _virtualTransactionService.TransferAsync(
                sourceVirtualAccountId: CollectMemberSavingsAccount.Id,
                destinationVirtualAccountId: membershipFeesPool.Id,
                amount: amount,
                scheduledTaskId: targetRow.TaskId,
                description: txDescription);
        }
        else
        {
            if (CollectRealAccount == null)
            {
                _notification.ShowWarning("حساب بانکی مقصد وصول حق عضویت را انتخاب کنید.");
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
                    destinationVirtualAccountId: membershipFeesPool.Id,
                    allocationAmount: amount,
                    scheduledTaskId: targetRow.TaskId,
                    allocationDescription: tx.Description);
                recordedTxId = recorded.Id;
            }
            else
            {
                var excess = amount - targetRow.RemainingAmount;
                var recorded = await _transactionService.RecordInboundAndAllocateAsync(
                    tx,
                    destinationVirtualAccountId: membershipFeesPool.Id,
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

        _notification.ShowSuccess($"وصول حق عضویت به مبلغ {CurrencyFormatHelper.FormatRial(amount, true)} با موفقیت ثبت شد.");
        IsDrawerOpen = false;
        await LoadAsync();

        var remainingAfter = Math.Max(0m, targetRow.RemainingAmount - amount);
        _ = SendSmsSafeAsync(new SmsEventNotificationRequest
        {
            EventType = SmsEventType.MembershipFeeCollected,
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

    private async Task UpdateFeeAsync()
    {
        if (SelectedRow == null) return;
        if (string.IsNullOrWhiteSpace(EditTitle))
        {
            _notification.ShowWarning("عنوان حق عضویت نمی‌تواند خالی باشد.");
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
                _notification.ShowWarning("مبلغ حق عضویت نامعتبر است.");
                return;
            }
            expected = parsed;
        }

        await _taskService.UpdateTaskAsync(SelectedRow.TaskId, EditTitle.Trim(), dueUtc, expected, EditNotes);
        _notification.ShowSuccess("اطلاعات حق عضویت بروزرسانی شد.");
        IsDrawerOpen = false;
        await LoadPageAsync();
    }

    private async Task CancelFeeAsync()
    {
        if (SelectedRow == null) return;
        await _taskService.CancelTaskAsync(SelectedRow.TaskId, "لغو حق عضویت توسط مدیر صندوق");
        _notification.ShowSuccess("حق عضویت انتخاب‌شده با موفقیت لغو شد.");
        IsDrawerOpen = false;
        await LoadPageAsync();
    }

    private async Task ExportAsync(bool allFiltered, bool isXlsx)
    {
        var rows = allFiltered
            ? await _queryService.ExportScheduledTasksAsync(BuildQueryRequest(), ScheduledTaskType.MembershipFee)
            : Rows.ToList();

        var scopeLabel = allFiltered ? "تمام نتایج فیلترشده از بک‌اند" : $"صفحه {Pagination.PageNumber} از {Pagination.TotalPages}";
        var ext = isXlsx ? ".xlsx" : ".csv";
        var filter = isXlsx ? "فایل اکسل (*.xlsx)|*.xlsx" : "فایل متنی فارسی (*.csv)|*.csv";
        var path = ExportDialogHelper.PromptSavePath($"گزارش_حق_عضویت_{DateTime.Now:yyyyMMdd_HHmm}", ext, filter);
        if (string.IsNullOrWhiteSpace(path)) return;

        var options = new ReportExportOptions("گزارش حق عضویت اعضای صندوق", scopeLabel, FilterBar.GetActiveSummaries());
        var cols = GetExportColumns();

        if (isXlsx) _exportService.ExportXlsx(path, rows, cols, options);
        else _exportService.ExportCsv(path, rows, cols, options);

        _notification.ShowSuccess($"خروجی گزارش ذخیره شد:\n{path}");
    }

    private async Task PrintFilteredAsync()
    {
        var rows = await _queryService.ExportScheduledTasksAsync(BuildQueryRequest(), ScheduledTaskType.MembershipFee);
        var options = new ReportExportOptions("گزارش حق عضویت اعضای صندوق", "تمام نتایج فیلترشده از بک‌اند", FilterBar.GetActiveSummaries());
        _exportService.ShowPrintPreview(rows, GetExportColumns(), options);
    }

    private static IReadOnlyList<ExportColumn<LoanOrInstallmentDto>> GetExportColumns() => new[]
    {
        new ExportColumn<LoanOrInstallmentDto>("کد سند", x => x.DocumentCode),
        new ExportColumn<LoanOrInstallmentDto>("نام عضو", x => x.BorrowerName),
        new ExportColumn<LoanOrInstallmentDto>("کد / شناسه ملی", x => x.BorrowerNationalId ?? "—"),
        new ExportColumn<LoanOrInstallmentDto>("عنوان حق عضویت", x => x.Title),
        new ExportColumn<LoanOrInstallmentDto>("نوع حق عضویت", x => x.FeeTypeDisplay ?? "—"),
        new ExportColumn<LoanOrInstallmentDto>("سال دوره", x => x.PeriodYear?.ToString() ?? "—"),
        new ExportColumn<LoanOrInstallmentDto>("ماه دوره", x => x.PeriodMonth?.ToString() ?? "—"),
        new ExportColumn<LoanOrInstallmentDto>("عنوان دوره", x => x.PeriodTitle ?? "—"),
        new ExportColumn<LoanOrInstallmentDto>("سررسید", x => PersianDateHelper.ToPersianDate(x.ScheduledAtUtc)),
        new ExportColumn<LoanOrInstallmentDto>("تاریخ پرداخت", x => x.PaidAtUtc.HasValue ? PersianDateHelper.ToPersianDate(x.PaidAtUtc.Value) : "—"),
        new ExportColumn<LoanOrInstallmentDto>("مبلغ حق عضویت (ریال)", x => x.ExpectedAmount, IsNumeric: true, IncludeInSum: true),
        new ExportColumn<LoanOrInstallmentDto>("وصول‌شده (ریال)", x => x.SettledAmount, IsNumeric: true, IncludeInSum: true),
        new ExportColumn<LoanOrInstallmentDto>("باقی‌مانده (ریال)", x => x.RemainingAmount, IsNumeric: true, IncludeInSum: true),
        new ExportColumn<LoanOrInstallmentDto>("وضعیت", x => x.StatusDisplay),
        new ExportColumn<LoanOrInstallmentDto>("توضیحات", x => x.Notes ?? "—")
    };

    private static IReadOnlyList<FilterColumnDefinition> BuildFilterColumns() => new[]
    {
        new FilterColumnDefinition { FieldName = nameof(LoanOrInstallmentDto.DocumentCode), DisplayLabel = "کد سند", DataType = FilterDataType.Text },
        new FilterColumnDefinition { FieldName = nameof(LoanOrInstallmentDto.BorrowerName), DisplayLabel = "نام عضو", DataType = FilterDataType.Text },
        new FilterColumnDefinition { FieldName = nameof(LoanOrInstallmentDto.BorrowerNationalId), DisplayLabel = "کد / شناسه ملی", DataType = FilterDataType.Text },
        new FilterColumnDefinition { FieldName = nameof(LoanOrInstallmentDto.Title), DisplayLabel = "عنوان حق عضویت", DataType = FilterDataType.Text },
        new FilterColumnDefinition { FieldName = nameof(LoanOrInstallmentDto.PeriodTitle), DisplayLabel = "عنوان دوره", DataType = FilterDataType.Text },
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
        new FilterColumnDefinition { FieldName = nameof(LoanOrInstallmentDto.PeriodYear), DisplayLabel = "سال دوره", DataType = FilterDataType.Numeric },
        new FilterColumnDefinition { FieldName = nameof(LoanOrInstallmentDto.PeriodMonth), DisplayLabel = "ماه دوره", DataType = FilterDataType.Numeric },
        new FilterColumnDefinition { FieldName = nameof(LoanOrInstallmentDto.ScheduledAtUtc), DisplayLabel = "تاریخ سررسید", DataType = FilterDataType.Date },
        new FilterColumnDefinition { FieldName = nameof(LoanOrInstallmentDto.CompletedAtUtc), DisplayLabel = "تاریخ پرداخت", DataType = FilterDataType.Date },
        new FilterColumnDefinition { FieldName = nameof(LoanOrInstallmentDto.ExpectedAmount), DisplayLabel = "مبلغ حق عضویت (ریال)", DataType = FilterDataType.Numeric },
        new FilterColumnDefinition { FieldName = nameof(LoanOrInstallmentDto.SettledAmount), DisplayLabel = "مبلغ وصول‌شده (ریال)", DataType = FilterDataType.Numeric },
        new FilterColumnDefinition { FieldName = nameof(LoanOrInstallmentDto.RemainingAmount), DisplayLabel = "مانده قابل وصول (ریال)", DataType = FilterDataType.Numeric },
        new FilterColumnDefinition { FieldName = nameof(LoanOrInstallmentDto.Notes), DisplayLabel = "توضیحات", DataType = FilterDataType.Text }
    };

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

    private async Task SendBatchMembershipFeeSmsAsync(IReadOnlyList<ScheduledTask> createdTasks)
    {
        foreach (var task in createdTasks)
        {
            await SendSmsSafeAsync(new SmsEventNotificationRequest
            {
                EventType = SmsEventType.MembershipFeeCreated,
                RecipientPartyId = task.AssigneePartyId,
                FundName = _fundContext.FundName,
                Amount = task.ExpectedAmount,
                Title = task.Title,
                DueDateUtc = task.ScheduledAtUtc,
                Description = task.Notes,
                RelatedScheduledTaskId = task.Id
            });
        }
    }

    private async Task SendSmsSafeAsync(SmsEventNotificationRequest request)
    {
        try
        {
            await _smsService.SendEventNotificationAsync(request);
        }
        catch (Exception ex)
        {
            App.LogException($"MembershipFeesViewModel.SendSmsSafeAsync({request.EventType})", ex);
        }
    }

    public void CloseDrawer() => IsDrawerOpen = false;
}
