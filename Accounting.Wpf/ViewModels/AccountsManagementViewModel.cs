using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Accounting.Core.Models;
using Accounting.Core.Services;
using Accounting.Wpf.Mvvm;
using Accounting.Wpf.Services;

namespace Accounting.Wpf.ViewModels;

public sealed record VirtualAccountDisplayItem(
    VirtualAccount Account,
    string AccountTypeDisplay,
    string OwnerDisplayName,
    bool IsSingletonSystemAccount);

public sealed record VirtualAccountTypeOption(
    VirtualAccountType AccountType,
    string DisplayName,
    bool RequiresOwner,
    bool AllowsOptionalOwner);

public sealed record OwnerPartyOption(
    Guid? PartyId,
    string DisplayName);

public sealed class AccountsManagementViewModel : ObservableObject, INavigableViewModel
{
    private static readonly HashSet<VirtualAccountType> SingletonTypes = new()
    {
        VirtualAccountType.UnallocatedHolding,
        VirtualAccountType.FundGeneralPool,
        VirtualAccountType.MembershipFees,
        VirtualAccountType.LoanInstallments,
        VirtualAccountType.OverpaymentRefundHolding
    };

    private readonly IRealAccountService _realAccountService;
    private readonly IVirtualAccountService _virtualAccountService;
    private readonly IPartyService _partyService;
    private readonly INotificationService _notification;
    private readonly SemaphoreSlim _queryGate = new(1, 1);

    private int _activeTabIndex; // 0 = Real Accounts, 1 = Virtual Accounts
    private bool _isLoading;
    private string _realSearchText = string.Empty;
    private bool _showInactiveReal = true;
    private string _virtualSearchText = string.Empty;
    private bool _showInactiveVirtual = true;

    private decimal _totalRealBalance;
    private decimal _totalVirtualBalance;
    private int _activeRealCount;
    private int _activeVirtualCount;

    // Side Drawer
    private bool _isDrawerOpen;
    private string _drawerTitle = string.Empty;
    private string? _drawerSubtitle;
    private int _drawerMode; // 0 = Create/Edit Real Account, 1 = Create/Edit Virtual Account
    private bool _isEditingExisting;
    private Guid? _editingAccountId;

    // Real Account Form
    private string _realTitle = string.Empty;
    private string _realBankName = string.Empty;
    private string _realAccountNumber = string.Empty;

    // Virtual Account Form
    private string _virtualTitle = string.Empty;
    private VirtualAccountTypeOption _selectedVirtualTypeOption;
    private OwnerPartyOption? _selectedVirtualOwnerOption;

    public AccountsManagementViewModel(
        IRealAccountService realAccountService,
        IVirtualAccountService virtualAccountService,
        IPartyService partyService,
        INotificationService notification)
    {
        _realAccountService = realAccountService;
        _virtualAccountService = virtualAccountService;
        _partyService = partyService;
        _notification = notification;

        CreatableVirtualTypes = new List<VirtualAccountTypeOption>
        {
            new(VirtualAccountType.Other, "سرفصل اختصاصی / سایر (سرمایه، درآمد، هزینه، ذخیره...)", RequiresOwner: false, AllowsOptionalOwner: true),
            new(VirtualAccountType.MemberPersonalBalance, "حساب پس‌انداز / سپرده عضو (نیازمند مالک)", RequiresOwner: true, AllowsOptionalOwner: false),
            new(VirtualAccountType.PrepaymentCredit, "اعتبار پیش‌پرداخت طرف حساب (نیازمند مالک)", RequiresOwner: true, AllowsOptionalOwner: false)
        };
        _selectedVirtualTypeOption = CreatableVirtualTypes[0];

        RefreshCommand = new AsyncRelayCommand(LoadAsync, onError: ex => _notification.ShowError(ex.Message));
        OpenNewAccountAutoCommand = new RelayCommand(() =>
        {
            if (ActiveTabIndex == 0) OpenNewRealDrawer();
            else OpenNewVirtualDrawer();
        });
        OpenNewRealDrawerCommand = new RelayCommand(OpenNewRealDrawer);
        OpenEditRealDrawerCommand = new RelayCommand(p => OpenEditRealDrawer(p as RealAccount));
        ToggleRealActiveCommand = new AsyncRelayCommand(p => ToggleRealActiveAsync(p as RealAccount), onError: ex => _notification.ShowError(ex.Message));

        OpenNewVirtualDrawerCommand = new RelayCommand(OpenNewVirtualDrawer);
        OpenEditVirtualDrawerCommand = new RelayCommand(p => OpenEditVirtualDrawer(p as VirtualAccountDisplayItem));
        ToggleVirtualActiveCommand = new AsyncRelayCommand(p => ToggleVirtualActiveAsync(p as VirtualAccountDisplayItem), onError: ex => _notification.ShowError(ex.Message));
        EnsureSingletonsCommand = new AsyncRelayCommand(EnsureSingletonsAsync, onError: ex => _notification.ShowError(ex.Message));

        SaveDrawerCommand = new AsyncRelayCommand(SaveDrawerAsync, onError: ex => _notification.ShowError(ex.Message));
        CloseDrawerCommand = new RelayCommand(CloseDrawer);
    }

    public string SectionTitle => "مدیریت حساب‌های واقعی و مجازی";

    public ObservableCollection<RealAccount> RealAccounts { get; } = new();
    public ObservableCollection<VirtualAccountDisplayItem> VirtualAccounts { get; } = new();
    public ObservableCollection<OwnerPartyOption> AvailableOwners { get; } = new();
    public IReadOnlyList<VirtualAccountTypeOption> CreatableVirtualTypes { get; }

    public ICommand RefreshCommand { get; }
    public ICommand OpenNewAccountAutoCommand { get; }
    public ICommand OpenNewRealDrawerCommand { get; }
    public ICommand OpenEditRealDrawerCommand { get; }
    public ICommand ToggleRealActiveCommand { get; }
    public ICommand OpenNewVirtualDrawerCommand { get; }
    public ICommand OpenEditVirtualDrawerCommand { get; }
    public ICommand ToggleVirtualActiveCommand { get; }
    public ICommand EnsureSingletonsCommand { get; }
    public ICommand SaveDrawerCommand { get; }
    public ICommand CloseDrawerCommand { get; }

    public int ActiveTabIndex
    {
        get => _activeTabIndex;
        set => SetProperty(ref _activeTabIndex, value);
    }

    public bool IsLoading { get => _isLoading; private set => SetProperty(ref _isLoading, value); }

    public string RealSearchText
    {
        get => _realSearchText;
        set
        {
            if (SetProperty(ref _realSearchText, value))
                _ = RunSafeReloadAsync(LoadRealAccountsAsync);
        }
    }

    public bool ShowInactiveReal
    {
        get => _showInactiveReal;
        set
        {
            if (SetProperty(ref _showInactiveReal, value))
                _ = RunSafeReloadAsync(LoadRealAccountsAsync);
        }
    }

    public string VirtualSearchText
    {
        get => _virtualSearchText;
        set
        {
            if (SetProperty(ref _virtualSearchText, value))
                _ = RunSafeReloadAsync(LoadVirtualAccountsAsync);
        }
    }

    public bool ShowInactiveVirtual
    {
        get => _showInactiveVirtual;
        set
        {
            if (SetProperty(ref _showInactiveVirtual, value))
                _ = RunSafeReloadAsync(LoadVirtualAccountsAsync);
        }
    }

    public decimal TotalRealBalance { get => _totalRealBalance; private set => SetProperty(ref _totalRealBalance, value); }
    public decimal TotalVirtualBalance { get => _totalVirtualBalance; private set => SetProperty(ref _totalVirtualBalance, value); }
    public int ActiveRealCount { get => _activeRealCount; private set => SetProperty(ref _activeRealCount, value); }
    public int ActiveVirtualCount { get => _activeVirtualCount; private set => SetProperty(ref _activeVirtualCount, value); }

    public bool IsDrawerOpen { get => _isDrawerOpen; set => SetProperty(ref _isDrawerOpen, value); }
    public string DrawerTitle { get => _drawerTitle; set => SetProperty(ref _drawerTitle, value); }
    public string? DrawerSubtitle { get => _drawerSubtitle; set => SetProperty(ref _drawerSubtitle, value); }
    public bool IsRealDrawerMode => _drawerMode == 0;
    public bool IsVirtualDrawerMode => _drawerMode == 1;
    public bool IsEditingExisting { get => _isEditingExisting; set => SetProperty(ref _isEditingExisting, value); }

    // Real Account Drawer Properties
    public string RealTitle { get => _realTitle; set => SetProperty(ref _realTitle, value); }
    public string RealBankName { get => _realBankName; set => SetProperty(ref _realBankName, value); }
    public string RealAccountNumber { get => _realAccountNumber; set => SetProperty(ref _realAccountNumber, value); }

    // Virtual Account Drawer Properties
    public string VirtualTitle { get => _virtualTitle; set => SetProperty(ref _virtualTitle, value); }

    public VirtualAccountTypeOption SelectedVirtualTypeOption
    {
        get => _selectedVirtualTypeOption;
        set
        {
            if (SetProperty(ref _selectedVirtualTypeOption, value))
            {
                OnPropertyChanged(nameof(RequiresVirtualOwner));
                OnPropertyChanged(nameof(CanSelectVirtualOwner));
                if (value.RequiresOwner && (SelectedVirtualOwnerOption is null || SelectedVirtualOwnerOption.PartyId is null))
                    SelectedVirtualOwnerOption = AvailableOwners.FirstOrDefault(o => o.PartyId.HasValue);
            }
        }
    }

    public bool RequiresVirtualOwner => SelectedVirtualTypeOption.RequiresOwner;
    public bool CanSelectVirtualOwner => SelectedVirtualTypeOption.RequiresOwner || SelectedVirtualTypeOption.AllowsOptionalOwner;

    public OwnerPartyOption? SelectedVirtualOwnerOption
    {
        get => _selectedVirtualOwnerOption;
        set => SetProperty(ref _selectedVirtualOwnerOption, value);
    }

    private async Task RunSafeReloadAsync(Func<Task> action)
    {
        await _queryGate.WaitAsync();
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            App.LogException("AccountsManagementViewModel.RunSafeReloadAsync", ex);
            _notification.ShowError($"خطا در بارگذاری حساب‌ها: {ex.InnerException?.Message ?? ex.Message}");
        }
        finally
        {
            _queryGate.Release();
        }
    }

    public async Task LoadAsync()
    {
        await _queryGate.WaitAsync();
        IsLoading = true;
        try
        {
            await LoadOwnersAsync();
            await LoadRealAccountsAsync();
            await LoadVirtualAccountsAsync();
        }
        finally
        {
            IsLoading = false;
            _queryGate.Release();
        }
    }

    private async Task LoadOwnersAsync()
    {
        var parties = await _partyService.SearchAsync(isActive: true);
        AvailableOwners.Clear();
        AvailableOwners.Add(new OwnerPartyOption(null, "بدون مالک (حساب عمومی صندوق)"));
        foreach (var party in parties)
        {
            var name = AccountingQueryService.ResolvePartyName(party);
            var tag = party.PartyType == PartyType.Organization ? "حقوقی" : "حقیقی";
            AvailableOwners.Add(new OwnerPartyOption(party.Id, $"{name} ({tag})"));
        }

        SelectedVirtualOwnerOption ??= AvailableOwners.FirstOrDefault();
    }

    private async Task LoadRealAccountsAsync()
    {
        var reals = await _realAccountService.SearchAsync(
            query: string.IsNullOrWhiteSpace(RealSearchText) ? null : RealSearchText,
            isActive: ShowInactiveReal ? null : true);

        RealAccounts.Clear();
        foreach (var r in reals) RealAccounts.Add(r);

        TotalRealBalance = reals.Sum(r => r.CurrentBalance);
        ActiveRealCount = reals.Count(r => r.IsActive);
    }

    private async Task LoadVirtualAccountsAsync()
    {
        var parties = await _partyService.SearchAsync(isActive: null);
        var partyNames = parties.ToDictionary(
            p => p.Id,
            AccountingQueryService.ResolvePartyName);

        var virtuals = await _virtualAccountService.SearchAsync(
            query: string.IsNullOrWhiteSpace(VirtualSearchText) ? null : VirtualSearchText,
            isActive: ShowInactiveVirtual ? null : true);

        VirtualAccounts.Clear();
        foreach (var v in virtuals)
        {
            var ownerName = v.OwnerPartyId.HasValue && partyNames.TryGetValue(v.OwnerPartyId.Value, out var name)
                ? name
                : "عمومی صندوق";
            VirtualAccounts.Add(new VirtualAccountDisplayItem(
                v,
                ResolveVirtualTypeDisplay(v.AccountType),
                ownerName,
                SingletonTypes.Contains(v.AccountType)));
        }

        TotalVirtualBalance = virtuals.Sum(v => v.Balance);
        ActiveVirtualCount = virtuals.Count(v => v.IsActive);
    }

    private void OpenNewRealDrawer()
    {
        _drawerMode = 0;
        OnPropertyChanged(nameof(IsRealDrawerMode));
        OnPropertyChanged(nameof(IsVirtualDrawerMode));

        IsEditingExisting = false;
        _editingAccountId = null;
        RealTitle = string.Empty;
        RealBankName = string.Empty;
        RealAccountNumber = string.Empty;

        DrawerTitle = "ایجاد حساب واقعی جدید";
        DrawerSubtitle = "حساب بانکی، کارت بانکی یا صندوق نقدی متعلق به موسسه";
        IsDrawerOpen = true;
    }

    private void OpenEditRealDrawer(RealAccount? account)
    {
        if (account is null) return;
        _drawerMode = 0;
        OnPropertyChanged(nameof(IsRealDrawerMode));
        OnPropertyChanged(nameof(IsVirtualDrawerMode));

        IsEditingExisting = true;
        _editingAccountId = account.Id;
        RealTitle = account.Title;
        RealBankName = account.BankName ?? string.Empty;
        RealAccountNumber = account.AccountOrCardNumber ?? string.Empty;

        DrawerTitle = "ویرایش حساب واقعی";
        DrawerSubtitle = account.Title;
        IsDrawerOpen = true;
    }

    private void OpenNewVirtualDrawer()
    {
        _drawerMode = 1;
        OnPropertyChanged(nameof(IsRealDrawerMode));
        OnPropertyChanged(nameof(IsVirtualDrawerMode));

        IsEditingExisting = false;
        _editingAccountId = null;
        VirtualTitle = string.Empty;
        SelectedVirtualTypeOption = CreatableVirtualTypes[0];
        SelectedVirtualOwnerOption = AvailableOwners.FirstOrDefault();

        DrawerTitle = "ایجاد حساب مجازی / سرفصل جدید";
        DrawerSubtitle = "حساب معین جهت دسته‌بندی وجوه در دفتر کل صندوق";
        IsDrawerOpen = true;
    }

    private void OpenEditVirtualDrawer(VirtualAccountDisplayItem? item)
    {
        if (item is null) return;
        _drawerMode = 1;
        OnPropertyChanged(nameof(IsRealDrawerMode));
        OnPropertyChanged(nameof(IsVirtualDrawerMode));

        IsEditingExisting = true;
        _editingAccountId = item.Account.Id;
        VirtualTitle = item.Account.Title;

        DrawerTitle = "تغییر عنوان حساب مجازی";
        DrawerSubtitle = $"{item.AccountTypeDisplay} | مالک: {item.OwnerDisplayName}";
        IsDrawerOpen = true;
    }

    private async Task SaveDrawerAsync()
    {
        if (IsRealDrawerMode)
        {
            if (string.IsNullOrWhiteSpace(RealTitle))
            {
                _notification.ShowWarning("عنوان حساب واقعی الزامی است.");
                return;
            }

            if (IsEditingExisting && _editingAccountId.HasValue)
            {
                await _realAccountService.UpdateAsync(_editingAccountId.Value, new RealAccount
                {
                    Title = RealTitle,
                    BankName = RealBankName,
                    AccountOrCardNumber = RealAccountNumber
                });
                _notification.ShowSuccess("مشخصات حساب واقعی بروزرسانی شد.");
            }
            else
            {
                await _realAccountService.CreateAsync(new RealAccount
                {
                    Title = RealTitle,
                    BankName = RealBankName,
                    AccountOrCardNumber = RealAccountNumber
                });
                _notification.ShowSuccess("حساب واقعی جدید با موفقیت ایجاد شد.");
            }
        }
        else
        {
            if (string.IsNullOrWhiteSpace(VirtualTitle))
            {
                _notification.ShowWarning("عنوان حساب مجازی الزامی است.");
                return;
            }

            if (IsEditingExisting && _editingAccountId.HasValue)
            {
                await _virtualAccountService.UpdateAsync(_editingAccountId.Value, new VirtualAccount
                {
                    Title = VirtualTitle
                });
                _notification.ShowSuccess("عنوان حساب مجازی بروزرسانی شد.");
            }
            else
            {
                var ownerId = SelectedVirtualOwnerOption?.PartyId;
                if (SelectedVirtualTypeOption.RequiresOwner && !ownerId.HasValue)
                {
                    _notification.ShowWarning("برای این نوع حساب مجازی، انتخاب مالک (عضو یا سازمان) الزامی است.");
                    return;
                }

                await _virtualAccountService.CreateAsync(new VirtualAccount
                {
                    Title = VirtualTitle.Trim(),
                    AccountType = SelectedVirtualTypeOption.AccountType,
                    OwnerPartyId = ownerId
                });
                _notification.ShowSuccess("حساب مجازی جدید با موفقیت ایجاد شد.");
            }
        }

        IsDrawerOpen = false;
        await LoadAsync();
    }

    private async Task ToggleRealActiveAsync(RealAccount? account)
    {
        if (account is null) return;
        var next = !account.IsActive;
        await _realAccountService.SetActiveStatusAsync(account.Id, next);
        _notification.ShowSuccess(next ? $"حساب «{account.Title}» فعال شد." : $"حساب «{account.Title}» غیرفعال شد.");
        await LoadRealAccountsAsync();
    }

    private async Task ToggleVirtualActiveAsync(VirtualAccountDisplayItem? item)
    {
        if (item is null) return;
        var next = !item.Account.IsActive;
        await _virtualAccountService.SetActiveStatusAsync(item.Account.Id, next);
        _notification.ShowSuccess(next ? $"حساب «{item.Account.Title}» فعال شد." : $"حساب «{item.Account.Title}» غیرفعال شد.");
        await LoadVirtualAccountsAsync();
    }

    private async Task EnsureSingletonsAsync()
    {
        await _virtualAccountService.GetOrCreateSingletonAsync(VirtualAccountType.UnallocatedHolding);
        await _virtualAccountService.GetOrCreateSingletonAsync(VirtualAccountType.FundGeneralPool);
        await _virtualAccountService.GetOrCreateSingletonAsync(VirtualAccountType.MembershipFees);
        await _virtualAccountService.GetOrCreateSingletonAsync(VirtualAccountType.LoanInstallments);
        await _virtualAccountService.GetOrCreateSingletonAsync(VirtualAccountType.OverpaymentRefundHolding);
        await LoadVirtualAccountsAsync();
        _notification.ShowSuccess("سرفصل‌های پایه صندوق بررسی و تکمیل شدند.");
    }

    private static string ResolveVirtualTypeDisplay(VirtualAccountType type) => type switch
    {
        VirtualAccountType.UnallocatedHolding => "مبالغ تخصیص‌نیافته (سیستمی)",
        VirtualAccountType.MemberPersonalBalance => "پس‌انداز / سپرده عضو",
        VirtualAccountType.FundGeneralPool => "حساب عمومی صندوق (سیستمی)",
        VirtualAccountType.MembershipFees => "حق عضویت (سیستمی)",
        VirtualAccountType.LoanInstallments => "اقساط وام (سیستمی)",
        VirtualAccountType.OverpaymentRefundHolding => "اضافه‌پرداختی قابل بازگشت (سیستمی)",
        VirtualAccountType.PrepaymentCredit => "اعتبار پیش‌پرداخت طرف حساب",
        VirtualAccountType.Other => "سرفصل اختصاصی / سایر",
        _ => type.ToString()
    };

    public void CloseDrawer() => IsDrawerOpen = false;
}
