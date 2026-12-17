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

namespace Accounting.Wpf.ViewModels;

public sealed class TableColumnToggleItem : ObservableObject
{
    private readonly Action _onChanged;
    private bool _isVisible;

    public TableColumnToggleItem(string header, bool isRecommendedSummary, bool isVisible, Action onChanged)
    {
        Header = header;
        IsRecommendedSummary = isRecommendedSummary;
        _isVisible = isVisible;
        _onChanged = onChanged;
    }

    public string Header { get; }
    public bool IsRecommendedSummary { get; }

    public bool IsVisible
    {
        get => _isVisible;
        set
        {
            if (SetProperty(ref _isVisible, value))
                _onChanged();
        }
    }

    internal void SetVisibleSilently(bool visible)
    {
        if (_isVisible != visible)
        {
            _isVisible = visible;
            OnPropertyChanged(nameof(IsVisible));
        }
    }
}

public sealed class TablePreferenceConfigItem : ObservableObject
{
    private int _visibleCount;

    public TablePreferenceConfigItem(string tableKey, string displayName, string sectionName, ObservableCollection<TableColumnToggleItem> columns)
    {
        TableKey = tableKey;
        DisplayName = displayName;
        SectionName = sectionName;
        Columns = columns;
        UpdateVisibleCount();
    }

    public string TableKey { get; }
    public string DisplayName { get; }
    public string SectionName { get; }
    public ObservableCollection<TableColumnToggleItem> Columns { get; }
    public int TotalCount => Columns.Count;

    public int VisibleCount
    {
        get => _visibleCount;
        private set
        {
            if (SetProperty(ref _visibleCount, value))
                OnPropertyChanged(nameof(CountSummary));
        }
    }

    public string CountSummary => $"{VisibleCount} از {TotalCount} ستون";

    public void UpdateVisibleCount()
    {
        VisibleCount = Columns.Count(c => c.IsVisible);
    }
}

public sealed class ReportsAndSettingsViewModel : ObservableObject, INavigableViewModel
{
    private readonly IAccountingQueryService _queryService;
    private readonly IRealAccountService _realAccountService;
    private readonly IVirtualAccountService _virtualAccountService;
    private readonly IPartyService _partyService;
    private readonly IFundContextService _fundContext;
    private readonly IReportExportService _exportService;
    private readonly ITableColumnPreferencesService _columnPrefs;
    private readonly IAuthService _authService;
    private readonly INotificationService _notification;

    private bool _isLoading;
    private bool _isSyncingColumnPrefs;
    private decimal _totalRealBalance;
    private decimal _totalVirtualBalance;
    private decimal _reconciliationDiff;
    private bool _isReconciled;

    private Guid? _fundPartyId;
    private string _fundName;
    private string _fundTradeName = string.Empty;
    private string _fundRegistrationNumber = string.Empty;
    private string _fundTaxId = string.Empty;
    private string _fundPhoneNumber = string.Empty;
    private string _fundEmail = string.Empty;
    private string _fundAddress = string.Empty;
    private string _fundExternalBankCardOrIban = string.Empty;
    private decimal _defaultAdminFeePercent;
    private int _defaultInstallmentCount;
    private string _databasePath;
    private TablePreferenceConfigItem? _selectedTableConfig;

    private string _currentUsername = string.Empty;
    private string _newUsername = string.Empty;
    private string _currentPassword = string.Empty;
    private string _newPassword = string.Empty;
    private string _confirmNewPassword = string.Empty;

    public ReportsAndSettingsViewModel(
        IAccountingQueryService queryService,
        IRealAccountService realAccountService,
        IVirtualAccountService virtualAccountService,
        IPartyService partyService,
        IFundContextService fundContext,
        IReportExportService exportService,
        ITableColumnPreferencesService columnPrefs,
        IAuthService authService,
        INotificationService notification)
    {
        _queryService = queryService;
        _realAccountService = realAccountService;
        _virtualAccountService = virtualAccountService;
        _partyService = partyService;
        _fundContext = fundContext;
        _exportService = exportService;
        _columnPrefs = columnPrefs;
        _authService = authService;
        _notification = notification;

        _fundName = fundContext.FundName;
        _defaultAdminFeePercent = fundContext.DefaultAdminFeePercent;
        _defaultInstallmentCount = fundContext.DefaultInstallmentCount;
        _databasePath = fundContext.DatabasePath;

        BuildColumnConfigs();
        _columnPrefs.PreferencesChanged += (_, _) => SyncColumnConfigsFromService();

        RefreshCommand = new AsyncRelayCommand(LoadAsync, onError: ex => _notification.ShowError(ex.Message));
        SaveSettingsCommand = new AsyncRelayCommand(SaveSettingsAsync, onError: ex => _notification.ShowError(ex.Message));
        EnsureSingletonsCommand = new AsyncRelayCommand(EnsureSingletonsAsync, onError: ex => _notification.ShowError(ex.Message));

        ExportTrialBalanceXlsxCommand = new AsyncRelayCommand(() => ExportTrialBalanceAsync(isXlsx: true), onError: ex => _notification.ShowError(ex.Message));
        ExportTrialBalanceCsvCommand = new AsyncRelayCommand(() => ExportTrialBalanceAsync(isXlsx: false), onError: ex => _notification.ShowError(ex.Message));
        PrintTrialBalanceCommand = new RelayCommand(PrintTrialBalance);
        ExportOverdueReportCommand = new AsyncRelayCommand(ExportOverdueReportAsync, onError: ex => _notification.ShowError(ex.Message));

        ApplySummaryPresetCommand = new RelayCommand(ApplySummaryPresetForSelected);
        ShowAllTableColumnsCommand = new RelayCommand(ShowAllColumnsForSelected);
        ApplySummaryToAllTablesCommand = new RelayCommand(ApplySummaryToAllTables);
        ShowAllToAllTablesCommand = new RelayCommand(ShowAllToAllTables);
        SaveColumnPreferencesCommand = new RelayCommand(SaveColumnPreferences);
        ChangeCredentialsCommand = new AsyncRelayCommand(ChangeCredentialsAsync, onError: ex => _notification.ShowError(ex.Message));
    }

    public event Action? CredentialsUpdated;

    public string SectionTitle => "گزارش‌های مالی و تنظیمات صندوق";

    public ObservableCollection<TrialBalanceRowDto> TrialBalanceRows { get; } = new();
    public ObservableCollection<TablePreferenceConfigItem> TableColumnConfigs { get; } = new();

    public ICommand RefreshCommand { get; }
    public ICommand SaveSettingsCommand { get; }
    public ICommand EnsureSingletonsCommand { get; }
    public ICommand ExportTrialBalanceXlsxCommand { get; }
    public ICommand ExportTrialBalanceCsvCommand { get; }
    public ICommand PrintTrialBalanceCommand { get; }
    public ICommand ExportOverdueReportCommand { get; }
    public ICommand ApplySummaryPresetCommand { get; }
    public ICommand ShowAllTableColumnsCommand { get; }
    public ICommand ApplySummaryToAllTablesCommand { get; }
    public ICommand ShowAllToAllTablesCommand { get; }
    public ICommand SaveColumnPreferencesCommand { get; }
    public ICommand ChangeCredentialsCommand { get; }

    public bool IsLoading { get => _isLoading; private set => SetProperty(ref _isLoading, value); }
    public decimal TotalRealBalance { get => _totalRealBalance; private set => SetProperty(ref _totalRealBalance, value); }
    public decimal TotalVirtualBalance { get => _totalVirtualBalance; private set => SetProperty(ref _totalVirtualBalance, value); }
    public decimal ReconciliationDiff { get => _reconciliationDiff; private set => SetProperty(ref _reconciliationDiff, value); }
    public bool IsReconciled { get => _isReconciled; private set => SetProperty(ref _isReconciled, value); }

    public string FundName { get => _fundName; set => SetProperty(ref _fundName, value); }
    public string FundTradeName { get => _fundTradeName; set => SetProperty(ref _fundTradeName, value); }
    public string FundRegistrationNumber { get => _fundRegistrationNumber; set => SetProperty(ref _fundRegistrationNumber, value); }
    public string FundTaxId { get => _fundTaxId; set => SetProperty(ref _fundTaxId, value); }
    public string FundPhoneNumber { get => _fundPhoneNumber; set => SetProperty(ref _fundPhoneNumber, value); }
    public string FundEmail { get => _fundEmail; set => SetProperty(ref _fundEmail, value); }
    public string FundAddress { get => _fundAddress; set => SetProperty(ref _fundAddress, value); }
    public string FundExternalBankCardOrIban { get => _fundExternalBankCardOrIban; set => SetProperty(ref _fundExternalBankCardOrIban, value); }
    public decimal DefaultAdminFeePercent { get => _defaultAdminFeePercent; set => SetProperty(ref _defaultAdminFeePercent, value); }
    public int DefaultInstallmentCount { get => _defaultInstallmentCount; set => SetProperty(ref _defaultInstallmentCount, value); }
    public string DatabasePath => _databasePath;

    public string CurrentUsername { get => _currentUsername; private set => SetProperty(ref _currentUsername, value); }
    public string NewUsername { get => _newUsername; set => SetProperty(ref _newUsername, value); }
    public string CurrentPassword { get => _currentPassword; set => SetProperty(ref _currentPassword, value); }
    public string NewPassword { get => _newPassword; set => SetProperty(ref _newPassword, value); }
    public string ConfirmNewPassword { get => _confirmNewPassword; set => SetProperty(ref _confirmNewPassword, value); }

    public TablePreferenceConfigItem? SelectedTableConfig
    {
        get => _selectedTableConfig;
        set => SetProperty(ref _selectedTableConfig, value);
    }

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            SyncColumnConfigsFromService();

            var username = await _authService.GetCurrentUsernameAsync();
            if (!string.IsNullOrWhiteSpace(username))
            {
                CurrentUsername = username;
                NewUsername = username;
            }

            var fundParty = await _fundContext.GetOrCreateFundPartyAsync();
            _fundPartyId = fundParty.Id;
            if (fundParty.Organization != null)
            {
                FundName = fundParty.Organization.LegalName;
                FundTradeName = fundParty.Organization.TradeName ?? string.Empty;
                FundRegistrationNumber = fundParty.Organization.RegistrationNumber ?? string.Empty;
                FundTaxId = fundParty.Organization.TaxId ?? string.Empty;
                FundPhoneNumber = fundParty.Organization.PhoneNumber ?? string.Empty;
                FundEmail = fundParty.Organization.Email ?? string.Empty;
                FundAddress = fundParty.Organization.Address ?? string.Empty;
                FundExternalBankCardOrIban = fundParty.Organization.ExternalBankCardOrIban ?? string.Empty;
            }

            var reals = await _realAccountService.SearchAsync(isActive: null);
            var trial = await _queryService.GetTrialBalanceAsync();
            TrialBalanceRows.Clear();
            foreach (var row in trial) TrialBalanceRows.Add(row);

            TotalRealBalance = reals.Sum(r => r.CurrentBalance);
            TotalVirtualBalance = trial.Sum(t => t.CurrentBalance);
            ReconciliationDiff = Math.Abs(TotalRealBalance - TotalVirtualBalance);
            IsReconciled = ReconciliationDiff < 0.01m;
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void BuildColumnConfigs()
    {
        TableColumnConfigs.Clear();
        foreach (var table in _columnPrefs.Tables)
        {
            var items = new ObservableCollection<TableColumnToggleItem>();
            TablePreferenceConfigItem? config = null;

            foreach (var col in table.Columns)
            {
                var header = col.Header;
                var visible = _columnPrefs.IsColumnVisible(table.TableKey, header);
                var item = new TableColumnToggleItem(
                    header,
                    col.IsRecommendedSummary,
                    visible,
                    () =>
                    {
                        if (_isSyncingColumnPrefs || config is null) return;
                        OnColumnItemToggled(config, header);
                    });
                items.Add(item);
            }

            config = new TablePreferenceConfigItem(table.TableKey, table.DisplayName, table.SectionName, items);
            TableColumnConfigs.Add(config);
        }

        SelectedTableConfig = TableColumnConfigs.FirstOrDefault();
    }

    private void OnColumnItemToggled(TablePreferenceConfigItem config, string header)
    {
        var item = config.Columns.FirstOrDefault(c => c.Header == header);
        if (item is null) return;

        _isSyncingColumnPrefs = true;
        try
        {
            _columnPrefs.SetColumnVisible(config.TableKey, header, item.IsVisible, save: true);
            var actualVisible = _columnPrefs.IsColumnVisible(config.TableKey, header);
            if (actualVisible != item.IsVisible)
            {
                item.SetVisibleSilently(actualVisible);
                _notification.ShowWarning("حداقل یک ستون باید در هر جدول فعال بماند.");
            }
            config.UpdateVisibleCount();
        }
        finally
        {
            _isSyncingColumnPrefs = false;
        }
    }

    private void SyncColumnConfigsFromService()
    {
        if (_isSyncingColumnPrefs) return;

        _isSyncingColumnPrefs = true;
        try
        {
            foreach (var config in TableColumnConfigs)
            {
                foreach (var col in config.Columns)
                {
                    col.SetVisibleSilently(_columnPrefs.IsColumnVisible(config.TableKey, col.Header));
                }
                config.UpdateVisibleCount();
            }
        }
        finally
        {
            _isSyncingColumnPrefs = false;
        }
    }

    private void ApplySummaryPresetForSelected()
    {
        if (SelectedTableConfig is null) return;
        _columnPrefs.ApplyRecommendedSummaryPreset(SelectedTableConfig.TableKey, save: true);
        SyncColumnConfigsFromService();
        _notification.ShowSuccess($"نمای خلاصه و کاربردی برای جدول «{SelectedTableConfig.DisplayName}» اعمال و ذخیره شد.");
    }

    private void ShowAllColumnsForSelected()
    {
        if (SelectedTableConfig is null) return;
        _columnPrefs.ShowAllColumns(SelectedTableConfig.TableKey, save: true);
        SyncColumnConfigsFromService();
        _notification.ShowSuccess($"تمام ستون‌های جدول «{SelectedTableConfig.DisplayName}» فعال و ذخیره شد.");
    }

    private void ApplySummaryToAllTables()
    {
        _isSyncingColumnPrefs = true;
        try
        {
            foreach (var table in _columnPrefs.Tables)
                _columnPrefs.ApplyRecommendedSummaryPreset(table.TableKey, save: false);
            _columnPrefs.Save();
        }
        finally
        {
            _isSyncingColumnPrefs = false;
        }
        SyncColumnConfigsFromService();
        _notification.ShowSuccess("نمای خلاصه و استاندارد روی تمام ۱۰ جدول برنامه اعمال و در تنظیمات ذخیره شد.");
    }

    private void ShowAllToAllTables()
    {
        _isSyncingColumnPrefs = true;
        try
        {
            foreach (var table in _columnPrefs.Tables)
                _columnPrefs.ShowAllColumns(table.TableKey, save: false);
            _columnPrefs.Save();
        }
        finally
        {
            _isSyncingColumnPrefs = false;
        }
        SyncColumnConfigsFromService();
        _notification.ShowSuccess("تمام ستون‌های همه جداول برنامه فعال و در تنظیمات ذخیره شد.");
    }

    private void SaveColumnPreferences()
    {
        _isSyncingColumnPrefs = true;
        try
        {
            foreach (var config in TableColumnConfigs)
            {
                var visible = config.Columns.Where(c => c.IsVisible).Select(c => c.Header);
                _columnPrefs.SetTableVisibleColumns(config.TableKey, visible, save: false);
            }
            _columnPrefs.Save();
        }
        finally
        {
            _isSyncingColumnPrefs = false;
        }
        SyncColumnConfigsFromService();
        _notification.ShowSuccess("تنظیمات ستون‌های نمایشی جداول با موفقیت ذخیره و روی تمام صفحات اعمال شد.");
    }

    private async Task SaveSettingsAsync()
    {
        if (string.IsNullOrWhiteSpace(FundName))
        {
            _notification.ShowWarning("نام رسمی صندوق نمی‌تواند خالی باشد.");
            return;
        }

        if (_fundPartyId.HasValue)
        {
            var updated = await _partyService.UpdateOrganizationAsync(_fundPartyId.Value, new OrganizationProfile
            {
                LegalName = FundName.Trim(),
                TradeName = string.IsNullOrWhiteSpace(FundTradeName) ? null : FundTradeName.Trim(),
                RegistrationNumber = string.IsNullOrWhiteSpace(FundRegistrationNumber) ? null : FundRegistrationNumber.Trim(),
                TaxId = string.IsNullOrWhiteSpace(FundTaxId) ? null : FundTaxId.Trim(),
                PhoneNumber = string.IsNullOrWhiteSpace(FundPhoneNumber) ? null : FundPhoneNumber.Trim(),
                Email = string.IsNullOrWhiteSpace(FundEmail) ? null : FundEmail.Trim(),
                Address = string.IsNullOrWhiteSpace(FundAddress) ? null : FundAddress.Trim(),
                ExternalBankCardOrIban = string.IsNullOrWhiteSpace(FundExternalBankCardOrIban) ? null : FundExternalBankCardOrIban.Trim()
            });
            _fundContext.SetActiveFundParty(updated);
        }

        _fundContext.FundName = FundName.Trim();
        _fundContext.DefaultAdminFeePercent = Math.Clamp(DefaultAdminFeePercent, 0m, 10m);
        _fundContext.DefaultInstallmentCount = Math.Clamp(DefaultInstallmentCount, 1, 120);
        _notification.ShowSuccess("مشخصات موسسه و تنظیمات صندوق در پایگاه داده ذخیره شد.");
    }

    private async Task ChangeCredentialsAsync()
    {
        if (string.IsNullOrEmpty(CurrentPassword))
        {
            _notification.ShowWarning("لطفاً برای تأیید هویت، رمز عبور فعلی خود را وارد کنید.");
            return;
        }

        var normalizedNewUsername = (NewUsername ?? string.Empty).Trim();
        if (normalizedNewUsername.Length < 3)
        {
            _notification.ShowWarning("نام کاربری جدید باید حداقل ۳ کاراکتر باشد.");
            return;
        }

        var hasNewPassword = !string.IsNullOrEmpty(NewPassword) || !string.IsNullOrEmpty(ConfirmNewPassword);
        if (hasNewPassword)
        {
            if (string.IsNullOrEmpty(NewPassword) || NewPassword.Length < 6)
            {
                _notification.ShowWarning("رمز عبور جدید باید حداقل ۶ کاراکتر باشد.");
                return;
            }

            if (!string.Equals(NewPassword, ConfirmNewPassword, StringComparison.Ordinal))
            {
                _notification.ShowWarning("رمز عبور جدید و تکرار آن با یکدیگر مطابقت ندارند.");
                return;
            }
        }
        else if (string.Equals(normalizedNewUsername, CurrentUsername, StringComparison.Ordinal))
        {
            _notification.ShowInfo("نام کاربری تغییر نکرده و رمز عبور جدیدی نیز وارد نشده است.");
            return;
        }

        IsLoading = true;
        try
        {
            var updated = await _authService.UpdateCredentialsAsync(
                CurrentPassword,
                normalizedNewUsername,
                NewPassword,
                ConfirmNewPassword);

            CurrentUsername = updated.Username;
            NewUsername = updated.Username;
            CurrentPassword = string.Empty;
            NewPassword = string.Empty;
            ConfirmNewPassword = string.Empty;
            CredentialsUpdated?.Invoke();

            _notification.ShowSuccess(hasNewPassword
                ? "نام کاربری و رمز عبور ورود با موفقیت تغییر کرد."
                : "نام کاربری ورود با موفقیت تغییر کرد.");
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task EnsureSingletonsAsync()
    {
        await _virtualAccountService.GetOrCreateSingletonAsync(VirtualAccountType.UnallocatedHolding);
        await _virtualAccountService.GetOrCreateSingletonAsync(VirtualAccountType.FundGeneralPool);
        await _virtualAccountService.GetOrCreateSingletonAsync(VirtualAccountType.MembershipFees);
        await _virtualAccountService.GetOrCreateSingletonAsync(VirtualAccountType.LoanInstallments);
        await _virtualAccountService.GetOrCreateSingletonAsync(VirtualAccountType.OverpaymentRefundHolding);
        await LoadAsync();
        _notification.ShowSuccess("سرفصل‌های پایه صندوق قرض‌الحسنه بررسی و تکمیل شدند.");
    }

    private async Task ExportTrialBalanceAsync(bool isXlsx)
    {
        var ext = isXlsx ? ".xlsx" : ".csv";
        var filter = isXlsx ? "فایل اکسل (*.xlsx)|*.xlsx" : "فایل متنی فارسی (*.csv)|*.csv";
        var path = ExportDialogHelper.PromptSavePath($"تراز_آزمایشی_{DateTime.Now:yyyyMMdd_HHmm}", ext, filter);
        if (string.IsNullOrWhiteSpace(path)) return;

        var rows = TrialBalanceRows.ToList();
        var cols = GetTrialColumns();
        var options = new ReportExportOptions(
            $"تراز آزمایشی سرفصل‌های حسابداری — {_fundContext.FundName}",
            "گزارش تجمیعی کامل از دفتر کل",
            new[] { IsReconciled ? "تطبیق واقعی و مجازی: تراز کامل (اختلاف صفر)" : $"اختلاف تطبیق: {CurrencyFormatHelper.FormatRial(ReconciliationDiff, true)}" });

        if (isXlsx) _exportService.ExportXlsx(path, rows, cols, options);
        else _exportService.ExportCsv(path, rows, cols, options);

        _notification.ShowSuccess($"فایل تراز آزمایشی ذخیره شد:\n{path}");
        await Task.CompletedTask;
    }

    private void PrintTrialBalance()
    {
        var options = new ReportExportOptions(
            $"تراز آزمایشی سرفصل‌های حسابداری — {_fundContext.FundName}",
            "تمام حساب‌های مجازی و سرفصل‌ها",
            Array.Empty<string>());
        _exportService.ShowPrintPreview(TrialBalanceRows.ToList(), GetTrialColumns(), options);
    }

    private async Task ExportOverdueReportAsync()
    {
        var overdue = await _queryService.ExportScheduledTasksAsync(new QueryRequest
        {
            Filters = new List<ColumnFilter>
            {
                new()
                {
                    FieldName = nameof(LoanOrInstallmentDto.Status),
                    DisplayLabel = "وضعیت",
                    DataType = FilterDataType.Selection,
                    Operator = FilterOperator.In,
                    SelectedValues = new List<string> { TaskExecutionStatus.Overdue.ToString() },
                    DisplaySummary = "معوق"
                }
            }
        }, ScheduledTaskType.LoanInstallment);

        var path = ExportDialogHelper.PromptSavePath($"اقساط_معوق_{DateTime.Now:yyyyMMdd}", ".xlsx", "فایل اکسل (*.xlsx)|*.xlsx");
        if (string.IsNullOrWhiteSpace(path)) return;

        var cols = new[]
        {
            new ExportColumn<LoanOrInstallmentDto>("کد قسط", x => x.DocumentCode),
            new ExportColumn<LoanOrInstallmentDto>("عنوان", x => x.Title),
            new ExportColumn<LoanOrInstallmentDto>("وام‌گیرنده", x => x.BorrowerName),
            new ExportColumn<LoanOrInstallmentDto>("تاریخ سررسید", x => PersianDateHelper.ToPersianDate(x.ScheduledAtUtc)),
            new ExportColumn<LoanOrInstallmentDto>("مبلغ قسط (ریال)", x => x.ExpectedAmount, IsNumeric: true, IncludeInSum: true),
            new ExportColumn<LoanOrInstallmentDto>("باقی‌مانده معوق (ریال)", x => x.RemainingAmount, IsNumeric: true, IncludeInSum: true)
        };

        _exportService.ExportXlsx(path, overdue, cols, new ReportExportOptions(
            "گزارش اقساط معوق صندوق",
            "تمام اقساط معوق از بک‌اند",
            new[] { "وضعیت: معوق" }));

        _notification.ShowSuccess($"گزارش {overdue.Count} قسط معوق در اکسل ذخیره شد.");
    }

    private static IReadOnlyList<ExportColumn<TrialBalanceRowDto>> GetTrialColumns() => new[]
    {
        new ExportColumn<TrialBalanceRowDto>("کد حساب", x => x.AccountCode),
        new ExportColumn<TrialBalanceRowDto>("عنوان حساب / سرفصل", x => x.AccountTitle),
        new ExportColumn<TrialBalanceRowDto>("گروه", x => x.AccountCategory),
        new ExportColumn<TrialBalanceRowDto>("مالک", x => x.OwnerName),
        new ExportColumn<TrialBalanceRowDto>("گردش بدهکار (ریال)", x => x.TotalDebit, IsNumeric: true, IncludeInSum: true),
        new ExportColumn<TrialBalanceRowDto>("گردش بستانکار (ریال)", x => x.TotalCredit, IsNumeric: true, IncludeInSum: true),
        new ExportColumn<TrialBalanceRowDto>("مانده فعلی (ریال)", x => x.CurrentBalance, IsNumeric: true, IncludeInSum: true),
        new ExportColumn<TrialBalanceRowDto>("وضعیت", x => x.IsActive ? "فعال" : "غیرفعال")
    };

    public void CloseDrawer() { }
}
