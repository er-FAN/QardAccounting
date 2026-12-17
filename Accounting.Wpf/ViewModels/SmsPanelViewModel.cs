using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Accounting.Core.Models;
using Accounting.Core.Services;
using Accounting.Wpf.Helpers;
using Accounting.Wpf.Mvvm;
using Accounting.Wpf.Services;

namespace Accounting.Wpf.ViewModels;

public sealed record SmsStatusFilterOption(SmsDeliveryStatus? Status, string DisplayName);
public sealed record SmsEventFilterOption(SmsEventType? EventType, string DisplayName);

public sealed class SelectableSmsMemberItem : ObservableObject
{
    private readonly Action _onChanged;
    private bool _isSelected;

    public SelectableSmsMemberItem(Guid partyId, string displayName, string? phoneNumber, Action onChanged)
    {
        PartyId = partyId;
        DisplayName = displayName;
        PhoneNumber = string.IsNullOrWhiteSpace(phoneNumber) ? "—" : phoneNumber.Trim();
        HasValidMobile = KavenegarSmsService.NormalizeIranianMobile(phoneNumber) is not null;
        _onChanged = onChanged;
    }

    public Guid PartyId { get; }
    public string DisplayName { get; }
    public string PhoneNumber { get; }
    public bool HasValidMobile { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value))
                _onChanged();
        }
    }

    public void SetSelectedSilent(bool selected) => SetProperty(ref _isSelected, selected, nameof(IsSelected));
}

public sealed class SmsTemplateEditorItem : ObservableObject
{
    private readonly Func<string> _getter;
    private readonly Action<string> _setter;
    private readonly Func<string> _fundNameProvider;

    public SmsTemplateEditorItem(
        SmsEventType eventType,
        string title,
        string triggerDescription,
        string defaultText,
        Func<string> getter,
        Action<string> setter,
        Func<string> fundNameProvider,
        IReadOnlyList<SmsTemplateTokenInfo> recommendedTokens)
    {
        EventType = eventType;
        Title = title;
        TriggerDescription = triggerDescription;
        DefaultText = defaultText;
        _getter = getter;
        _setter = setter;
        _fundNameProvider = fundNameProvider;
        RecommendedTokens = recommendedTokens;
    }

    public SmsEventType EventType { get; }
    public string Title { get; }
    public string TriggerDescription { get; }
    public string DefaultText { get; }
    public IReadOnlyList<SmsTemplateTokenInfo> RecommendedTokens { get; }

    public string TemplateText
    {
        get => _getter();
        set
        {
            if (_getter() == value)
                return;
            _setter(value);
            NotifyChanged();
        }
    }

    public string PreviewText => KavenegarSmsService.RenderSamplePreview(_getter(), _fundNameProvider(), EventType);

    public string CharacterSummary
    {
        get
        {
            var previewLen = PreviewText.Length;
            var rawLen = _getter().Length;
            var parts = previewLen == 0 ? 0 : (previewLen <= 70 ? 1 : (int)Math.Ceiling(previewLen / 67.0));
            return $"طول الگو: {rawLen} کاراکتر • پیش‌نمایش نمونه: {previewLen} کاراکتر (حدود {parts} صفحه پیامک فارسی)";
        }
    }

    public void ResetToDefault()
    {
        TemplateText = DefaultText;
    }

    public void NotifyChanged()
    {
        OnPropertyChanged(nameof(TemplateText));
        OnPropertyChanged(nameof(PreviewText));
        OnPropertyChanged(nameof(CharacterSummary));
    }
}

public sealed class SmsPanelViewModel : ObservableObject, INavigableViewModel
{
    private readonly ISmsService _smsService;
    private readonly IPartyService _partyService;
    private readonly IFundContextService _fundContext;
    private readonly INotificationService _notification;
    private readonly SemaphoreSlim _loadGate = new(1, 1);

    private readonly List<SelectableSmsMemberItem> _allMembers = new();

    private int _activeTabIndex; // 0 = Logs, 1 = Send & Reminders, 2 = Kavenegar Settings
    private bool _isLoading;

    // Tab 0: Logs & KPIs
    private int _totalLogsCount;
    private int _deliveredOrSentCount;
    private int _queuedCount;
    private int _failedOrSkippedCount;
    private string _logSearchText = string.Empty;
    private SmsStatusFilterOption _selectedStatusFilter;
    private SmsEventFilterOption _selectedEventFilter;
    private SmsLog? _selectedLog;
    private int _pageNumber = 1;
    private int _pageSize = 30;
    private int _totalPages = 1;

    // Drawer for inspecting SMS log
    private bool _isDrawerOpen;
    private string _drawerTitle = string.Empty;
    private string? _drawerSubtitle;

    // Tab 1: Manual / Bulk Composer & Reminders
    private bool _sendToSelectedMembersMode = true;
    private string _memberSearchText = string.Empty;
    private string _manualRecipientName = string.Empty;
    private string _manualPhoneNumber = string.Empty;
    private string _composerMessageText = string.Empty;
    private string _lastReminderSummary = "هنوز بررسی دستی سررسید در این نشست اجرا نشده است.";

    // Tab 2: Kavenegar Settings & Templates
    private bool _isEnabled;
    private string _apiKey = string.Empty;
    private string _senderLineNumber = string.Empty;
    private bool _sendOnMemberCreated = true;
    private bool _sendOnDeposit = true;
    private bool _sendOnWithdrawal = true;
    private bool _sendOnLoanDisbursed = true;
    private bool _sendOnInstallmentCollected = true;
    private bool _sendOnMembershipFeeCreated = true;
    private bool _sendOnMembershipFeeCollected = true;
    private bool _sendOnRealTransaction = true;
    private bool _enableInstallmentDueReminder = true;
    private string _installmentReminderDaysBeforeText = "3";
    private bool _sendOnInstallmentDueDay = true;
    private bool _enableMembershipFeeDueReminder = true;
    private string _membershipFeeReminderDaysBeforeText = "3";
    private bool _sendOnMembershipFeeDueDay = true;
    private bool _autoSendDueRemindersOnStartup = true;

    private string _templateMemberCreated = string.Empty;
    private string _templateDeposit = string.Empty;
    private string _templateWithdrawal = string.Empty;
    private string _templateLoanDisbursed = string.Empty;
    private string _templateInstallmentCollected = string.Empty;
    private string _templateMembershipFeeCreated = string.Empty;
    private string _templateMembershipFeeCollected = string.Empty;
    private string _templateRealTransaction = string.Empty;
    private string _templateInstallmentDueReminder = string.Empty;
    private string _templateMembershipFeeDueReminder = string.Empty;

    private string? _connectionTestMessage;
    private bool _connectionTestSucceeded;
    private bool _hasSavedApiKey;
    private string _savedApiStatusText = "وضعیت ذخیره: کلید API هنوز در دیتابیس ذخیره نشده است.";
    private SmsTemplateEditorItem? _selectedTemplateItem;

    public SmsPanelViewModel(
        ISmsService smsService,
        IPartyService partyService,
        IFundContextService fundContext,
        INotificationService notification)
    {
        _smsService = smsService;
        _partyService = partyService;
        _fundContext = fundContext;
        _notification = notification;

        StatusFilters = new List<SmsStatusFilterOption>
        {
            new(null, "همه وضعیت‌ها"),
            new(SmsDeliveryStatus.Delivered, "تحویل‌شده به گیرنده"),
            new(SmsDeliveryStatus.SentToOperator, "ارسال به مخابرات"),
            new(SmsDeliveryStatus.Queued, "در صف کاوه‌نگار"),
            new(SmsDeliveryStatus.Pending, "در انتظار"),
            new(SmsDeliveryStatus.Undelivered, "تحویل‌نشده"),
            new(SmsDeliveryStatus.Failed, "ناموفق / خطا"),
            new(SmsDeliveryStatus.Skipped, "ردشده (بدون شماره)"),
            new(SmsDeliveryStatus.Cancelled, "لغوشده")
        };
        _selectedStatusFilter = StatusFilters[0];

        EventFilters = new List<SmsEventFilterOption>
        {
            new(null, "همه رویدادها"),
            new(SmsEventType.Manual, "ارسال دستی / گروهی"),
            new(SmsEventType.MemberCreated, "ثبت عضو جدید"),
            new(SmsEventType.Deposit, "واریز به سپرده"),
            new(SmsEventType.Withdrawal, "برداشت از سپرده"),
            new(SmsEventType.LoanDisbursed, "پرداخت تسهیلات"),
            new(SmsEventType.InstallmentCollected, "وصول قسط وام"),
            new(SmsEventType.MembershipFeeCreated, "تعریف حق عضویت"),
            new(SmsEventType.MembershipFeeCollected, "وصول حق عضویت"),
            new(SmsEventType.RealTransaction, "تراکنش واقعی"),
            new(SmsEventType.InstallmentDueBeforeReminder, "یادآور پیش از سررسید قسط"),
            new(SmsEventType.InstallmentDueDayReminder, "یادآور روز سررسید قسط"),
            new(SmsEventType.MembershipFeeDueBeforeReminder, "یادآور پیش از سررسید حق عضویت"),
            new(SmsEventType.MembershipFeeDueDayReminder, "یادآور روز سررسید حق عضویت")
        };
        _selectedEventFilter = EventFilters[0];

        RefreshCommand = new AsyncRelayCommand(LoadAsync, onError: ex => _notification.ShowError(ex.Message));
        SearchLogsCommand = new AsyncRelayCommand(async () => { PageNumber = 1; await LoadLogsOnlyAsync(); }, onError: ex => _notification.ShowError(ex.Message));
        PrevPageCommand = new AsyncRelayCommand(async () => { if (PageNumber > 1) { PageNumber--; await LoadLogsOnlyAsync(); } }, () => PageNumber > 1, ex => _notification.ShowError(ex.Message));
        NextPageCommand = new AsyncRelayCommand(async () => { if (PageNumber < TotalPages) { PageNumber++; await LoadLogsOnlyAsync(); } }, () => PageNumber < TotalPages, ex => _notification.ShowError(ex.Message));
        RefreshStatusesCommand = new AsyncRelayCommand(RefreshStatusesAsync, onError: ex => _notification.ShowError(ex.Message));
        ProcessRemindersCommand = new AsyncRelayCommand(ProcessRemindersNowAsync, onError: ex => _notification.ShowError(ex.Message));
        InspectLogCommand = new RelayCommand(p => OpenInspectDrawer(p as SmsLog ?? SelectedLog));
        ResendLogCommand = new AsyncRelayCommand(p => ResendLogAsync(p as SmsLog ?? SelectedLog), onError: ex => _notification.ShowError(ex.Message));
        CloseDrawerCommand = new RelayCommand(CloseDrawer);

        SelectAllMembersCommand = new RelayCommand(SelectAllFilteredMembers);
        ClearMembersSelectionCommand = new RelayCommand(ClearAllMembersSelection);
        InsertTokenCommand = new RelayCommand(p => InsertTokenIntoComposer(p?.ToString()));
        SendComposerSmsCommand = new AsyncRelayCommand(SendComposerSmsAsync, onError: ex => _notification.ShowError(ex.Message));

        SaveApiConnectionCommand = new AsyncRelayCommand(SaveApiConnectionAsync, onError: ex => _notification.ShowError(ex.Message));
        TestKavenegarCommand = new AsyncRelayCommand(TestKavenegarAsync, onError: ex => _notification.ShowError(ex.Message));
        SaveSettingsCommand = new AsyncRelayCommand(SaveSettingsAsync, onError: ex => _notification.ShowError(ex.Message));
        ResetDefaultTemplatesCommand = new RelayCommand(ResetDefaultTemplates);
        ResetSelectedTemplateCommand = new RelayCommand(ResetSelectedTemplate);
        InsertTemplateTokenCommand = new RelayCommand(p => InsertTokenIntoSelectedTemplate(p?.ToString()));

        InitializeTemplateEditors();
    }

    public string SectionTitle => "پنل پیامکی کاوه‌نگار و یادآورهای هوشمند";

    public ObservableCollection<SmsLog> Logs { get; } = new();
    public ObservableCollection<SelectableSmsMemberItem> FilteredMembers { get; } = new();
    public ObservableCollection<SmsTemplateEditorItem> TemplateItems { get; } = new();
    public IReadOnlyList<SmsTemplateTokenInfo> AllTemplateTokens => KavenegarSmsService.AvailableTemplateTokens;
    public IReadOnlyList<SmsStatusFilterOption> StatusFilters { get; }
    public IReadOnlyList<SmsEventFilterOption> EventFilters { get; }

    public ICommand RefreshCommand { get; }
    public ICommand SearchLogsCommand { get; }
    public ICommand PrevPageCommand { get; }
    public ICommand NextPageCommand { get; }
    public ICommand RefreshStatusesCommand { get; }
    public ICommand ProcessRemindersCommand { get; }
    public ICommand InspectLogCommand { get; }
    public ICommand ResendLogCommand { get; }
    public ICommand CloseDrawerCommand { get; }
    public ICommand SelectAllMembersCommand { get; }
    public ICommand ClearMembersSelectionCommand { get; }
    public ICommand InsertTokenCommand { get; }
    public ICommand SendComposerSmsCommand { get; }
    public ICommand SaveApiConnectionCommand { get; }
    public ICommand TestKavenegarCommand { get; }
    public ICommand SaveSettingsCommand { get; }
    public ICommand ResetDefaultTemplatesCommand { get; }
    public ICommand ResetSelectedTemplateCommand { get; }
    public ICommand InsertTemplateTokenCommand { get; }

    public int ActiveTabIndex { get => _activeTabIndex; set => SetProperty(ref _activeTabIndex, value); }
    public bool IsLoading { get => _isLoading; private set => SetProperty(ref _isLoading, value); }

    public int TotalLogsCount { get => _totalLogsCount; private set => SetProperty(ref _totalLogsCount, value); }
    public int DeliveredOrSentCount { get => _deliveredOrSentCount; private set => SetProperty(ref _deliveredOrSentCount, value); }
    public int QueuedCount { get => _queuedCount; private set => SetProperty(ref _queuedCount, value); }
    public int FailedOrSkippedCount { get => _failedOrSkippedCount; private set => SetProperty(ref _failedOrSkippedCount, value); }

    public string LogSearchText { get => _logSearchText; set => SetProperty(ref _logSearchText, value); }

    public SmsStatusFilterOption SelectedStatusFilter
    {
        get => _selectedStatusFilter;
        set
        {
            if (SetProperty(ref _selectedStatusFilter, value))
                _ = SafeFilterReloadAsync();
        }
    }

    public SmsEventFilterOption SelectedEventFilter
    {
        get => _selectedEventFilter;
        set
        {
            if (SetProperty(ref _selectedEventFilter, value))
                _ = SafeFilterReloadAsync();
        }
    }

    public SmsLog? SelectedLog { get => _selectedLog; set => SetProperty(ref _selectedLog, value); }

    public int PageNumber
    {
        get => _pageNumber;
        private set
        {
            if (SetProperty(ref _pageNumber, value))
            {
                OnPropertyChanged(nameof(PaginationSummary));
                RelayCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public int TotalPages
    {
        get => _totalPages;
        private set
        {
            if (SetProperty(ref _totalPages, value))
            {
                OnPropertyChanged(nameof(PaginationSummary));
                RelayCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string PaginationSummary => $"صفحه {PageNumber} از {TotalPages} ({TotalLogsCount:N0} پیامک)";

    public bool IsDrawerOpen { get => _isDrawerOpen; set => SetProperty(ref _isDrawerOpen, value); }
    public string DrawerTitle { get => _drawerTitle; set => SetProperty(ref _drawerTitle, value); }
    public string? DrawerSubtitle { get => _drawerSubtitle; set => SetProperty(ref _drawerSubtitle, value); }

    // Composer Properties
    public bool SendToSelectedMembersMode
    {
        get => _sendToSelectedMembersMode;
        set
        {
            if (SetProperty(ref _sendToSelectedMembersMode, value))
                OnPropertyChanged(nameof(SendToManualPhoneMode));
        }
    }

    public bool SendToManualPhoneMode
    {
        get => !_sendToSelectedMembersMode;
        set => SendToSelectedMembersMode = !value;
    }

    public string MemberSearchText
    {
        get => _memberSearchText;
        set
        {
            if (SetProperty(ref _memberSearchText, value))
                ApplyMemberFilter();
        }
    }

    public int SelectedMembersCount => _allMembers.Count(m => m.IsSelected);
    public string ManualRecipientName { get => _manualRecipientName; set => SetProperty(ref _manualRecipientName, value); }
    public string ManualPhoneNumber { get => _manualPhoneNumber; set => SetProperty(ref _manualPhoneNumber, value); }

    public string ComposerMessageText
    {
        get => _composerMessageText;
        set
        {
            if (SetProperty(ref _composerMessageText, value))
                OnPropertyChanged(nameof(ComposerCharacterSummary));
        }
    }

    public string ComposerCharacterSummary
    {
        get
        {
            var len = ComposerMessageText?.Length ?? 0;
            var parts = len == 0 ? 0 : (len <= 70 ? 1 : (int)Math.Ceiling(len / 67.0));
            return $"{len} کاراکتر (تخمین {parts} صفحه پیامک فارسی)";
        }
    }

    public string LastReminderSummary { get => _lastReminderSummary; private set => SetProperty(ref _lastReminderSummary, value); }

    // Settings Properties
    public bool IsEnabled { get => _isEnabled; set => SetProperty(ref _isEnabled, value); }
    public string ApiKey { get => _apiKey; set => SetProperty(ref _apiKey, value); }
    public string SenderLineNumber { get => _senderLineNumber; set => SetProperty(ref _senderLineNumber, value); }

    public bool SendOnMemberCreated { get => _sendOnMemberCreated; set => SetProperty(ref _sendOnMemberCreated, value); }
    public bool SendOnDeposit { get => _sendOnDeposit; set => SetProperty(ref _sendOnDeposit, value); }
    public bool SendOnWithdrawal { get => _sendOnWithdrawal; set => SetProperty(ref _sendOnWithdrawal, value); }
    public bool SendOnLoanDisbursed { get => _sendOnLoanDisbursed; set => SetProperty(ref _sendOnLoanDisbursed, value); }
    public bool SendOnInstallmentCollected { get => _sendOnInstallmentCollected; set => SetProperty(ref _sendOnInstallmentCollected, value); }
    public bool SendOnMembershipFeeCreated { get => _sendOnMembershipFeeCreated; set => SetProperty(ref _sendOnMembershipFeeCreated, value); }
    public bool SendOnMembershipFeeCollected { get => _sendOnMembershipFeeCollected; set => SetProperty(ref _sendOnMembershipFeeCollected, value); }
    public bool SendOnRealTransaction { get => _sendOnRealTransaction; set => SetProperty(ref _sendOnRealTransaction, value); }

    public bool EnableInstallmentDueReminder { get => _enableInstallmentDueReminder; set => SetProperty(ref _enableInstallmentDueReminder, value); }
    public string InstallmentReminderDaysBeforeText { get => _installmentReminderDaysBeforeText; set => SetProperty(ref _installmentReminderDaysBeforeText, value); }
    public bool SendOnInstallmentDueDay { get => _sendOnInstallmentDueDay; set => SetProperty(ref _sendOnInstallmentDueDay, value); }

    public bool EnableMembershipFeeDueReminder { get => _enableMembershipFeeDueReminder; set => SetProperty(ref _enableMembershipFeeDueReminder, value); }
    public string MembershipFeeReminderDaysBeforeText { get => _membershipFeeReminderDaysBeforeText; set => SetProperty(ref _membershipFeeReminderDaysBeforeText, value); }
    public bool SendOnMembershipFeeDueDay { get => _sendOnMembershipFeeDueDay; set => SetProperty(ref _sendOnMembershipFeeDueDay, value); }
    public bool AutoSendDueRemindersOnStartup { get => _autoSendDueRemindersOnStartup; set => SetProperty(ref _autoSendDueRemindersOnStartup, value); }

    public string TemplateMemberCreated { get => _templateMemberCreated; set => SetProperty(ref _templateMemberCreated, value); }
    public string TemplateDeposit { get => _templateDeposit; set => SetProperty(ref _templateDeposit, value); }
    public string TemplateWithdrawal { get => _templateWithdrawal; set => SetProperty(ref _templateWithdrawal, value); }
    public string TemplateLoanDisbursed { get => _templateLoanDisbursed; set => SetProperty(ref _templateLoanDisbursed, value); }
    public string TemplateInstallmentCollected { get => _templateInstallmentCollected; set => SetProperty(ref _templateInstallmentCollected, value); }
    public string TemplateMembershipFeeCreated { get => _templateMembershipFeeCreated; set => SetProperty(ref _templateMembershipFeeCreated, value); }
    public string TemplateMembershipFeeCollected { get => _templateMembershipFeeCollected; set => SetProperty(ref _templateMembershipFeeCollected, value); }
    public string TemplateRealTransaction { get => _templateRealTransaction; set => SetProperty(ref _templateRealTransaction, value); }
    public string TemplateInstallmentDueReminder { get => _templateInstallmentDueReminder; set => SetProperty(ref _templateInstallmentDueReminder, value); }
    public string TemplateMembershipFeeDueReminder { get => _templateMembershipFeeDueReminder; set => SetProperty(ref _templateMembershipFeeDueReminder, value); }

    public string? ConnectionTestMessage { get => _connectionTestMessage; private set => SetProperty(ref _connectionTestMessage, value); }
    public bool ConnectionTestSucceeded { get => _connectionTestSucceeded; private set => SetProperty(ref _connectionTestSucceeded, value); }
    public bool HasSavedApiKey { get => _hasSavedApiKey; private set => SetProperty(ref _hasSavedApiKey, value); }
    public string SavedApiStatusText { get => _savedApiStatusText; private set => SetProperty(ref _savedApiStatusText, value); }

    public SmsTemplateEditorItem? SelectedTemplateItem
    {
        get => _selectedTemplateItem;
        set => SetProperty(ref _selectedTemplateItem, value);
    }

    public async Task LoadAsync()
    {
        await _loadGate.WaitAsync();
        IsLoading = true;
        try
        {
            await LoadSettingsInternalAsync();
            await LoadMembersInternalAsync();
            await LoadLogsInternalAsync();
        }
        finally
        {
            IsLoading = false;
            _loadGate.Release();
        }
    }

    private async Task SafeFilterReloadAsync()
    {
        try
        {
            PageNumber = 1;
            await LoadLogsOnlyAsync();
        }
        catch (Exception ex)
        {
            App.LogException("SmsPanelViewModel.SafeFilterReloadAsync", ex);
            _notification.ShowError(ex.InnerException?.Message ?? ex.Message);
        }
    }

    private async Task LoadLogsOnlyAsync()
    {
        await _loadGate.WaitAsync();
        IsLoading = true;
        try
        {
            await LoadLogsInternalAsync();
        }
        finally
        {
            IsLoading = false;
            _loadGate.Release();
        }
    }

    private async Task LoadSettingsInternalAsync()
    {
        var s = await _smsService.GetSettingsAsync();
        IsEnabled = s.IsEnabled;
        ApiKey = s.ApiKey ?? string.Empty;
        SenderLineNumber = s.SenderLineNumber ?? string.Empty;

        SendOnMemberCreated = s.SendOnMemberCreated;
        SendOnDeposit = s.SendOnDeposit;
        SendOnWithdrawal = s.SendOnWithdrawal;
        SendOnLoanDisbursed = s.SendOnLoanDisbursed;
        SendOnInstallmentCollected = s.SendOnInstallmentCollected;
        SendOnMembershipFeeCreated = s.SendOnMembershipFeeCreated;
        SendOnMembershipFeeCollected = s.SendOnMembershipFeeCollected;
        SendOnRealTransaction = s.SendOnRealTransaction;

        EnableInstallmentDueReminder = s.EnableInstallmentDueReminder;
        InstallmentReminderDaysBeforeText = s.InstallmentReminderDaysBefore.ToString(CultureInfo.InvariantCulture);
        SendOnInstallmentDueDay = s.SendOnInstallmentDueDay;

        EnableMembershipFeeDueReminder = s.EnableMembershipFeeDueReminder;
        MembershipFeeReminderDaysBeforeText = s.MembershipFeeReminderDaysBefore.ToString(CultureInfo.InvariantCulture);
        SendOnMembershipFeeDueDay = s.SendOnMembershipFeeDueDay;
        AutoSendDueRemindersOnStartup = s.AutoSendDueRemindersOnStartup;

        TemplateMemberCreated = s.TemplateMemberCreated;
        TemplateDeposit = s.TemplateDeposit;
        TemplateWithdrawal = s.TemplateWithdrawal;
        TemplateLoanDisbursed = s.TemplateLoanDisbursed;
        TemplateInstallmentCollected = s.TemplateInstallmentCollected;
        TemplateMembershipFeeCreated = s.TemplateMembershipFeeCreated;
        TemplateMembershipFeeCollected = s.TemplateMembershipFeeCollected;
        TemplateRealTransaction = s.TemplateRealTransaction;
        TemplateInstallmentDueReminder = s.TemplateInstallmentDueReminder;
        TemplateMembershipFeeDueReminder = s.TemplateMembershipFeeDueReminder;
        UpdateSavedApiStatus(s.ApiKey, s.IsEnabled);
        RefreshTemplateEditors();
    }

    private async Task LoadMembersInternalAsync()
    {
        var fund = await _fundContext.GetOrCreateFundPartyAsync();
        var parties = await _partyService.SearchAsync(isActive: true);

        _allMembers.Clear();
        foreach (var p in parties.Where(x => x.Id != fund.Id))
        {
            var name = AccountingQueryService.ResolvePartyName(p);
            var phone = p.PartyType == PartyType.Individual ? p.Individual?.PhoneNumber : p.Organization?.PhoneNumber;
            _allMembers.Add(new SelectableSmsMemberItem(p.Id, name, phone, () => OnPropertyChanged(nameof(SelectedMembersCount))));
        }

        ApplyMemberFilter();
        OnPropertyChanged(nameof(SelectedMembersCount));
    }

    private async Task LoadLogsInternalAsync()
    {
        var result = await _smsService.QueryLogsAsync(
            LogSearchText,
            SelectedStatusFilter?.Status,
            SelectedEventFilter?.EventType,
            PageNumber,
            _pageSize);

        Logs.Clear();
        foreach (var log in result.Items)
            Logs.Add(log);

        TotalLogsCount = result.TotalCount;
        DeliveredOrSentCount = result.DeliveredOrSentCount;
        QueuedCount = result.QueuedCount;
        FailedOrSkippedCount = result.FailedOrSkippedCount;
        TotalPages = Math.Max(1, (int)Math.Ceiling(result.TotalCount / (double)_pageSize));
        if (PageNumber > TotalPages)
            PageNumber = TotalPages;

        OnPropertyChanged(nameof(PaginationSummary));
        RelayCommand.RaiseCanExecuteChanged();
    }

    private void ApplyMemberFilter()
    {
        var term = PersianDateHelper.NormalizeDigits(MemberSearchText.Trim());
        FilteredMembers.Clear();

        foreach (var m in _allMembers)
        {
            if (string.IsNullOrEmpty(term)
                || m.DisplayName.Contains(term, StringComparison.OrdinalIgnoreCase)
                || m.PhoneNumber.Contains(term, StringComparison.OrdinalIgnoreCase))
            {
                FilteredMembers.Add(m);
            }
        }
    }

    private void SelectAllFilteredMembers()
    {
        foreach (var m in FilteredMembers)
            m.SetSelectedSilent(true);
        OnPropertyChanged(nameof(SelectedMembersCount));
    }

    private void ClearAllMembersSelection()
    {
        foreach (var m in _allMembers)
            m.SetSelectedSilent(false);
        OnPropertyChanged(nameof(SelectedMembersCount));
    }

    private void InsertTokenIntoComposer(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return;
        ComposerMessageText = string.IsNullOrEmpty(ComposerMessageText)
            ? token
            : $"{ComposerMessageText.TrimEnd()} {token}";
    }

    private void OpenInspectDrawer(SmsLog? log)
    {
        if (log is null) return;
        SelectedLog = log;
        DrawerTitle = $"جزئیات پیامک — {log.RecipientName}";
        DrawerSubtitle = $"{log.PhoneNumber} • {PersianDateHelper.ToPersianDate(log.CreatedAtUtc, includeTime: true)}";
        IsDrawerOpen = true;
    }

    private async Task RefreshStatusesAsync()
    {
        IsLoading = true;
        try
        {
            var updated = await _smsService.RefreshPendingStatusesAsync();
            await LoadLogsInternalAsync();
            _notification.ShowSuccess(updated > 0
                ? $"وضعیت تحویل {updated} پیامک از کاوه‌نگار بروزرسانی شد."
                : "پیامک در حال انتظاری برای بروزرسانی وضعیت یافت نشد.");
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task ProcessRemindersNowAsync()
    {
        IsLoading = true;
        try
        {
            var res = await _smsService.ProcessDueRemindersAsync(_fundContext.FundName, onlyWhenStartupAutoEnabled: false);
            LastReminderSummary = res.SummaryMessage;
            await LoadLogsInternalAsync();
            _notification.ShowInfo(res.SummaryMessage);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task ResendLogAsync(SmsLog? log)
    {
        if (log is null) return;
        IsLoading = true;
        try
        {
            var res = await _smsService.ResendLogAsync(log.Id);
            await LoadLogsInternalAsync();
            if (res.Succeeded)
                _notification.ShowSuccess(res.Message);
            else
                _notification.ShowWarning(res.Message);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task SendComposerSmsAsync()
    {
        if (string.IsNullOrWhiteSpace(ComposerMessageText))
        {
            _notification.ShowWarning("متن پیامک را وارد کنید.");
            return;
        }

        IsLoading = true;
        try
        {
            if (SendToSelectedMembersMode)
            {
                var targets = _allMembers
                    .Where(m => m.IsSelected)
                    .Select(m => (m.PartyId, m.DisplayName, m.PhoneNumber))
                    .ToList();

                if (targets.Count == 0)
                {
                    _notification.ShowWarning("حداقل یک عضو را از فهرست انتخاب کنید.");
                    return;
                }

                var results = await _smsService.SendBulkManualSmsAsync(targets, ComposerMessageText, _fundContext.FundName);
                var sent = results.Count(r => r.Succeeded);
                var failed = results.Count - sent;

                await LoadLogsInternalAsync();
                if (failed == 0)
                {
                    ComposerMessageText = string.Empty;
                    _notification.ShowSuccess($"{sent} پیامک با موفقیت ارسال و در تاریخچه ثبت شد.");
                }
                else
                {
                    _notification.ShowWarning($"نتیجه ارسال گروهی: {sent} موفق، {failed} ناموفق/بدون شماره معتبر.");
                }
            }
            else
            {
                var res = await _smsService.SendManualSmsAsync(
                    recipientPartyId: null,
                    ManualRecipientName,
                    ManualPhoneNumber,
                    ComposerMessageText);

                await LoadLogsInternalAsync();
                if (res.Succeeded)
                {
                    ComposerMessageText = string.Empty;
                    _notification.ShowSuccess(res.Message);
                }
                else
                {
                    _notification.ShowWarning(res.Message);
                }
            }
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task SaveApiConnectionAsync()
    {
        if (string.IsNullOrWhiteSpace(ApiKey) && !HasSavedApiKey)
        {
            _notification.ShowWarning("ابتدا کلید API کاوه‌نگار را در کادر بالا وارد کنید و سپس دکمه ذخیره را بزنید.");
            return;
        }

        IsLoading = true;
        try
        {
            var saved = await _smsService.SaveConnectionSettingsAsync(IsEnabled, ApiKey, SenderLineNumber);
            IsEnabled = saved.IsEnabled;
            ApiKey = saved.ApiKey ?? string.Empty;
            SenderLineNumber = saved.SenderLineNumber ?? string.Empty;
            UpdateSavedApiStatus(saved.ApiKey, saved.IsEnabled);

            if (string.IsNullOrWhiteSpace(saved.ApiKey))
            {
                _notification.ShowInfo("کلید API از تنظیمات پاک و در دیتابیس ثبت شد.");
            }
            else if (!saved.IsEnabled)
            {
                _notification.ShowSuccess("کلید API با موفقیت در دیتابیس ذخیره شد. برای ارسال خودکار پیامک‌ها، تیک «فعال‌سازی ارسال خودکار پیامک» را نیز فعال کنید.");
            }
            else
            {
                _notification.ShowSuccess("کلید API کاوه‌نگار و شماره خط با موفقیت در دیتابیس ذخیره شد.");
            }
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void UpdateSavedApiStatus(string? savedApiKey, bool isEnabled)
    {
        var trimmed = savedApiKey?.Trim();
        HasSavedApiKey = !string.IsNullOrWhiteSpace(trimmed);

        if (!HasSavedApiKey)
        {
            SavedApiStatusText = "وضعیت ذخیره: کلید API هنوز در دیتابیس ذخیره نشده است.";
            return;
        }

        var tail = trimmed!.Length > 6 ? trimmed[^6..] : trimmed;
        var activeState = isEnabled ? "فعال" : "غیرفعال (تیک فعال‌سازی خاموش است)";
        SavedApiStatusText = $"وضعیت ذخیره: کلید API در دیتابیس ذخیره شده است (پایان: ••••{tail} | ارسال خودکار: {activeState})";
    }

    private async Task TestKavenegarAsync()
    {
        IsLoading = true;
        try
        {
            var res = await _smsService.TestAccountInfoAsync(ApiKey);
            ConnectionTestSucceeded = res.Succeeded;

            if (res.Succeeded)
            {
                var exp = res.ExpireDateUtc.HasValue
                    ? PersianDateHelper.ToPersianDate(res.ExpireDateUtc.Value)
                    : "نامحدود";
                ConnectionTestMessage = $"{res.Message} | اعتبار باقیمانده: {res.RemainCredit:N0} ریال | انقضا: {exp} | نوع حساب: {res.AccountType ?? "—"}";
                _notification.ShowSuccess(ConnectionTestMessage);
            }
            else
            {
                ConnectionTestMessage = res.Message;
                _notification.ShowWarning(res.Message);
            }
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task SaveSettingsAsync()
    {
        if (!int.TryParse(PersianDateHelper.NormalizeDigits(InstallmentReminderDaysBeforeText.Trim()), out var instDays) || instDays < 0 || instDays > 60)
        {
            _notification.ShowWarning("تعداد روز یادآور پیش از سررسید قسط باید عددی بین ۰ تا ۶۰ باشد.");
            return;
        }

        if (!int.TryParse(PersianDateHelper.NormalizeDigits(MembershipFeeReminderDaysBeforeText.Trim()), out var feeDays) || feeDays < 0 || feeDays > 60)
        {
            _notification.ShowWarning("تعداد روز یادآور پیش از سررسید حق عضویت باید عددی بین ۰ تا ۶۰ باشد.");
            return;
        }

        if (IsEnabled && string.IsNullOrWhiteSpace(ApiKey))
        {
            _notification.ShowWarning("برای فعال‌سازی سرویس پیامک، کلید API کاوه‌نگار را وارد کنید.");
            return;
        }

        IsLoading = true;
        try
        {
            var updated = new SmsSettings
            {
                IsEnabled = IsEnabled,
                ApiKey = ApiKey,
                SenderLineNumber = SenderLineNumber,
                SendOnMemberCreated = SendOnMemberCreated,
                SendOnDeposit = SendOnDeposit,
                SendOnWithdrawal = SendOnWithdrawal,
                SendOnLoanDisbursed = SendOnLoanDisbursed,
                SendOnInstallmentCollected = SendOnInstallmentCollected,
                SendOnMembershipFeeCreated = SendOnMembershipFeeCreated,
                SendOnMembershipFeeCollected = SendOnMembershipFeeCollected,
                SendOnRealTransaction = SendOnRealTransaction,
                EnableInstallmentDueReminder = EnableInstallmentDueReminder,
                InstallmentReminderDaysBefore = instDays,
                SendOnInstallmentDueDay = SendOnInstallmentDueDay,
                EnableMembershipFeeDueReminder = EnableMembershipFeeDueReminder,
                MembershipFeeReminderDaysBefore = feeDays,
                SendOnMembershipFeeDueDay = SendOnMembershipFeeDueDay,
                AutoSendDueRemindersOnStartup = AutoSendDueRemindersOnStartup,
                TemplateMemberCreated = TemplateMemberCreated,
                TemplateDeposit = TemplateDeposit,
                TemplateWithdrawal = TemplateWithdrawal,
                TemplateLoanDisbursed = TemplateLoanDisbursed,
                TemplateInstallmentCollected = TemplateInstallmentCollected,
                TemplateMembershipFeeCreated = TemplateMembershipFeeCreated,
                TemplateMembershipFeeCollected = TemplateMembershipFeeCollected,
                TemplateRealTransaction = TemplateRealTransaction,
                TemplateInstallmentDueReminder = TemplateInstallmentDueReminder,
                TemplateMembershipFeeDueReminder = TemplateMembershipFeeDueReminder
            };

            await _smsService.SaveSettingsAsync(updated);
            await LoadSettingsInternalAsync();
            _notification.ShowSuccess("تنظیمات پنل پیامکی کاوه‌نگار با موفقیت ذخیره شد.");
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void ResetDefaultTemplates()
    {
        var defaults = new SmsSettings();
        TemplateMemberCreated = defaults.TemplateMemberCreated;
        TemplateDeposit = defaults.TemplateDeposit;
        TemplateWithdrawal = defaults.TemplateWithdrawal;
        TemplateLoanDisbursed = defaults.TemplateLoanDisbursed;
        TemplateInstallmentCollected = defaults.TemplateInstallmentCollected;
        TemplateMembershipFeeCreated = defaults.TemplateMembershipFeeCreated;
        TemplateMembershipFeeCollected = defaults.TemplateMembershipFeeCollected;
        TemplateRealTransaction = defaults.TemplateRealTransaction;
        TemplateInstallmentDueReminder = defaults.TemplateInstallmentDueReminder;
        TemplateMembershipFeeDueReminder = defaults.TemplateMembershipFeeDueReminder;
        RefreshTemplateEditors();
        _notification.ShowInfo("تمام الگوهای پیامک به متن پیش‌فرض فارسی بازنشانی شدند (برای ثبت نهایی «ذخیره تنظیمات» را بزنید).");
    }

    private void ResetSelectedTemplate()
    {
        if (SelectedTemplateItem is null) return;
        SelectedTemplateItem.ResetToDefault();
        _notification.ShowInfo($"الگوی «{SelectedTemplateItem.Title}» به متن پیش‌فرض فارسی بازنشانی شد.");
    }

    private void InsertTokenIntoSelectedTemplate(string? token)
    {
        if (SelectedTemplateItem is null || string.IsNullOrWhiteSpace(token))
            return;

        var current = SelectedTemplateItem.TemplateText ?? string.Empty;
        SelectedTemplateItem.TemplateText = string.IsNullOrEmpty(current)
            ? token
            : $"{current.TrimEnd()} {token}";
    }

    private void RefreshTemplateEditors()
    {
        foreach (var item in TemplateItems)
            item.NotifyChanged();
    }

    private void InitializeTemplateEditors()
    {
        var defaults = new SmsSettings();
        var byTag = KavenegarSmsService.AvailableTemplateTokens.ToDictionary(t => t.Tag, StringComparer.Ordinal);
        IReadOnlyList<SmsTemplateTokenInfo> Pick(params string[] tags) =>
            tags.Where(byTag.ContainsKey).Select(t => byTag[t]).ToList();

        TemplateItems.Clear();
        TemplateItems.Add(new SmsTemplateEditorItem(
            SmsEventType.MemberCreated,
            "ثبت عضو جدید",
            "بلافاصله پس از ثبت عضو جدید در صندوق ارسال می‌شود.",
            defaults.TemplateMemberCreated,
            () => TemplateMemberCreated,
            v => TemplateMemberCreated = v,
            () => _fundContext.FundName,
            Pick("{نام}", "{صندوق}", "{تاریخ}")));

        TemplateItems.Add(new SmsTemplateEditorItem(
            SmsEventType.Deposit,
            "واریز به پس‌انداز",
            "پس از واریز وجه به حساب پس‌انداز عضو ارسال می‌شود.",
            defaults.TemplateDeposit,
            () => TemplateDeposit,
            v => TemplateDeposit = v,
            () => _fundContext.FundName,
            Pick("{نام}", "{مبلغ}", "{موجودی}", "{تاریخ}", "{صندوق}", "{شماره_پیگیری}")));

        TemplateItems.Add(new SmsTemplateEditorItem(
            SmsEventType.Withdrawal,
            "برداشت از پس‌انداز",
            "پس از ثبت برداشت از حساب پس‌انداز عضو ارسال می‌شود.",
            defaults.TemplateWithdrawal,
            () => TemplateWithdrawal,
            v => TemplateWithdrawal = v,
            () => _fundContext.FundName,
            Pick("{نام}", "{مبلغ}", "{موجودی}", "{تاریخ}", "{صندوق}", "{شماره_پیگیری}")));

        TemplateItems.Add(new SmsTemplateEditorItem(
            SmsEventType.LoanDisbursed,
            "پرداخت تسهیلات (وام)",
            "پس از ثبت و پرداخت وام جدید به وام‌گیرنده ارسال می‌شود.",
            defaults.TemplateLoanDisbursed,
            () => TemplateLoanDisbursed,
            v => TemplateLoanDisbursed = v,
            () => _fundContext.FundName,
            Pick("{نام}", "{عنوان}", "{مبلغ}", "{سررسید}", "{تاریخ}", "{صندوق}", "{شماره_پیگیری}")));

        TemplateItems.Add(new SmsTemplateEditorItem(
            SmsEventType.InstallmentCollected,
            "وصول قسط وام",
            "پس از ثبت وصول هر قسط وام به عضو ارسال می‌شود.",
            defaults.TemplateInstallmentCollected,
            () => TemplateInstallmentCollected,
            v => TemplateInstallmentCollected = v,
            () => _fundContext.FundName,
            Pick("{نام}", "{عنوان}", "{مبلغ}", "{موجودی}", "{تاریخ}", "{صندوق}", "{شماره_پیگیری}")));

        TemplateItems.Add(new SmsTemplateEditorItem(
            SmsEventType.MembershipFeeCreated,
            "تعریف حق عضویت جدید",
            "هنگام تعریف حق عضویت جدید (تکی یا گروهی) برای عضو ارسال می‌شود.",
            defaults.TemplateMembershipFeeCreated,
            () => TemplateMembershipFeeCreated,
            v => TemplateMembershipFeeCreated = v,
            () => _fundContext.FundName,
            Pick("{نام}", "{عنوان}", "{مبلغ}", "{سررسید}", "{صندوق}")));

        TemplateItems.Add(new SmsTemplateEditorItem(
            SmsEventType.MembershipFeeCollected,
            "وصول حق عضویت",
            "پس از پرداخت و وصول حق عضویت به عضو ارسال می‌شود.",
            defaults.TemplateMembershipFeeCollected,
            () => TemplateMembershipFeeCollected,
            v => TemplateMembershipFeeCollected = v,
            () => _fundContext.FundName,
            Pick("{نام}", "{عنوان}", "{مبلغ}", "{موجودی}", "{تاریخ}", "{صندوق}", "{شماره_پیگیری}")));

        TemplateItems.Add(new SmsTemplateEditorItem(
            SmsEventType.RealTransaction,
            "سایر تراکنش‌های واقعی",
            "هنگام ثبت دریافت یا پرداخت واقعی در دفتر روزنامه ارسال می‌شود.",
            defaults.TemplateRealTransaction,
            () => TemplateRealTransaction,
            v => TemplateRealTransaction = v,
            () => _fundContext.FundName,
            Pick("{نام}", "{توضیحات}", "{مبلغ}", "{تاریخ}", "{صندوق}", "{شماره_پیگیری}")));

        TemplateItems.Add(new SmsTemplateEditorItem(
            SmsEventType.InstallmentDueBeforeReminder,
            "یادآور سررسید قسط",
            "چند روز قبل از سررسید و در روز دقیق سررسید قسط ارسال می‌شود.",
            defaults.TemplateInstallmentDueReminder,
            () => TemplateInstallmentDueReminder,
            v => TemplateInstallmentDueReminder = v,
            () => _fundContext.FundName,
            Pick("{نام}", "{عنوان}", "{مبلغ}", "{وضعیت_سررسید}", "{سررسید}", "{روز_مانده}", "{صندوق}")));

        TemplateItems.Add(new SmsTemplateEditorItem(
            SmsEventType.MembershipFeeDueBeforeReminder,
            "یادآور سررسید حق عضویت",
            "چند روز قبل از سررسید و در روز دقیق سررسید حق عضویت ارسال می‌شود.",
            defaults.TemplateMembershipFeeDueReminder,
            () => TemplateMembershipFeeDueReminder,
            v => TemplateMembershipFeeDueReminder = v,
            () => _fundContext.FundName,
            Pick("{نام}", "{عنوان}", "{مبلغ}", "{وضعیت_سررسید}", "{سررسید}", "{روز_مانده}", "{صندوق}")));

        _selectedTemplateItem = TemplateItems.FirstOrDefault();
    }

    public void CloseDrawer() => IsDrawerOpen = false;
}
