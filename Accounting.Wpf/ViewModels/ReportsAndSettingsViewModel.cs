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

public sealed class ReportsAndSettingsViewModel : ObservableObject, INavigableViewModel
{
    private readonly IAccountingQueryService _queryService;
    private readonly IRealAccountService _realAccountService;
    private readonly IVirtualAccountService _virtualAccountService;
    private readonly IPartyService _partyService;
    private readonly IFundContextService _fundContext;
    private readonly IReportExportService _exportService;
    private readonly INotificationService _notification;

    private bool _isLoading;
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

    // New Real Account form
    private string _newRealTitle = string.Empty;
    private string _newRealBankName = string.Empty;
    private string _newRealAccountNumber = string.Empty;

    public ReportsAndSettingsViewModel(
        IAccountingQueryService queryService,
        IRealAccountService realAccountService,
        IVirtualAccountService virtualAccountService,
        IPartyService partyService,
        IFundContextService fundContext,
        IReportExportService exportService,
        INotificationService notification)
    {
        _queryService = queryService;
        _realAccountService = realAccountService;
        _virtualAccountService = virtualAccountService;
        _partyService = partyService;
        _fundContext = fundContext;
        _exportService = exportService;
        _notification = notification;

        _fundName = fundContext.FundName;
        _defaultAdminFeePercent = fundContext.DefaultAdminFeePercent;
        _defaultInstallmentCount = fundContext.DefaultInstallmentCount;
        _databasePath = fundContext.DatabasePath;

        RefreshCommand = new AsyncRelayCommand(LoadAsync, onError: ex => _notification.ShowError(ex.Message));
        SaveSettingsCommand = new AsyncRelayCommand(SaveSettingsAsync, onError: ex => _notification.ShowError(ex.Message));
        CreateRealAccountCommand = new AsyncRelayCommand(CreateRealAccountAsync, onError: ex => _notification.ShowError(ex.Message));
        ToggleRealAccountActiveCommand = new AsyncRelayCommand(p => ToggleRealAccountActiveAsync(p as RealAccount), onError: ex => _notification.ShowError(ex.Message));
        EnsureSingletonsCommand = new AsyncRelayCommand(EnsureSingletonsAsync, onError: ex => _notification.ShowError(ex.Message));

        ExportTrialBalanceXlsxCommand = new AsyncRelayCommand(() => ExportTrialBalanceAsync(isXlsx: true), onError: ex => _notification.ShowError(ex.Message));
        ExportTrialBalanceCsvCommand = new AsyncRelayCommand(() => ExportTrialBalanceAsync(isXlsx: false), onError: ex => _notification.ShowError(ex.Message));
        PrintTrialBalanceCommand = new RelayCommand(PrintTrialBalance);
        ExportOverdueReportCommand = new AsyncRelayCommand(ExportOverdueReportAsync, onError: ex => _notification.ShowError(ex.Message));
    }

    public string SectionTitle => "گزارش‌های مالی و تنظیمات صندوق";

    public ObservableCollection<TrialBalanceRowDto> TrialBalanceRows { get; } = new();
    public ObservableCollection<RealAccount> RealAccounts { get; } = new();

    public ICommand RefreshCommand { get; }
    public ICommand SaveSettingsCommand { get; }
    public ICommand CreateRealAccountCommand { get; }
    public ICommand ToggleRealAccountActiveCommand { get; }
    public ICommand EnsureSingletonsCommand { get; }
    public ICommand ExportTrialBalanceXlsxCommand { get; }
    public ICommand ExportTrialBalanceCsvCommand { get; }
    public ICommand PrintTrialBalanceCommand { get; }
    public ICommand ExportOverdueReportCommand { get; }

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

    public string NewRealTitle { get => _newRealTitle; set => SetProperty(ref _newRealTitle, value); }
    public string NewRealBankName { get => _newRealBankName; set => SetProperty(ref _newRealBankName, value); }
    public string NewRealAccountNumber { get => _newRealAccountNumber; set => SetProperty(ref _newRealAccountNumber, value); }

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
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
            RealAccounts.Clear();
            foreach (var r in reals) RealAccounts.Add(r);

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

    private async Task CreateRealAccountAsync()
    {
        if (string.IsNullOrWhiteSpace(NewRealTitle))
        {
            _notification.ShowWarning("عنوان حساب بانکی یا صندوق نقدی را وارد کنید.");
            return;
        }

        await _realAccountService.CreateAsync(new RealAccount
        {
            Title = NewRealTitle,
            BankName = NewRealBankName,
            AccountOrCardNumber = NewRealAccountNumber
        });

        NewRealTitle = string.Empty;
        NewRealBankName = string.Empty;
        NewRealAccountNumber = string.Empty;
        await LoadAsync();
        _notification.ShowSuccess("حساب واقعی جدید با موجودی اولیه صفر ایجاد شد.");
    }

    private async Task ToggleRealAccountActiveAsync(RealAccount? account)
    {
        if (account is null) return;
        var next = !account.IsActive;
        await _realAccountService.SetActiveStatusAsync(account.Id, next);
        await LoadAsync();
        _notification.ShowSuccess(next ? $"حساب «{account.Title}» فعال شد." : $"حساب «{account.Title}» غیرفعال شد.");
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
        var filter = isXlsx ? "Excel Workbook (*.xlsx)|*.xlsx" : "CSV UTF-8 (*.csv)|*.csv";
        var path = ExportDialogHelper.PromptSavePath($"TrialBalance_{DateTime.Now:yyyyMMdd_HHmm}", ext, filter);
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

        var path = ExportDialogHelper.PromptSavePath($"OverdueInstallments_{DateTime.Now:yyyyMMdd}", ".xlsx", "Excel Workbook (*.xlsx)|*.xlsx");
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
