using System;
using System.Threading.Tasks;
using System.Windows.Input;
using Accounting.Wpf.Mvvm;
using Accounting.Wpf.Services;

namespace Accounting.Wpf.ViewModels;

public sealed class AuthViewModel : ObservableObject
{
    private readonly IAuthService _authService;

    private bool _isRegistrationMode;
    private bool _isBusy;
    private string? _errorMessage;
    private string _registeredInstitutionName = string.Empty;

    // Registration fields
    private string _legalName = string.Empty;
    private string _tradeName = string.Empty;
    private string _registrationNumber = string.Empty;
    private string _taxId = string.Empty;
    private string _phoneNumber = string.Empty;
    private string _email = string.Empty;
    private string _address = string.Empty;
    private string _bankCardOrIban = string.Empty;
    private bool _createInitialRealAccount = true;
    private string _initialRealAccountTitle = "حساب اصلی / صندوق نقدی";
    private string _initialRealAccountBankName = string.Empty;
    private string _registerUsername = "admin";
    private string _registerPassword = string.Empty;
    private string _registerConfirmPassword = string.Empty;

    // Login fields
    private string _loginUsername = string.Empty;
    private string _loginPassword = string.Empty;

    public AuthViewModel(IAuthService authService)
    {
        _authService = authService;

        SubmitRegistrationCommand = new AsyncRelayCommand(
            SubmitRegistrationAsync,
            () => !IsBusy,
            ex => ErrorMessage = ex.Message);

        SubmitLoginCommand = new AsyncRelayCommand(
            SubmitLoginAsync,
            () => !IsBusy,
            ex => ErrorMessage = ex.Message);
    }

    public event Action? Authenticated;

    public ICommand SubmitRegistrationCommand { get; }
    public ICommand SubmitLoginCommand { get; }

    public bool IsRegistrationMode
    {
        get => _isRegistrationMode;
        private set
        {
            if (SetProperty(ref _isRegistrationMode, value))
                OnPropertyChanged(nameof(IsLoginMode));
        }
    }

    public bool IsLoginMode => !IsRegistrationMode;

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        set => SetProperty(ref _errorMessage, value);
    }

    public string RegisteredInstitutionName
    {
        get => _registeredInstitutionName;
        private set => SetProperty(ref _registeredInstitutionName, value);
    }

    // Registration Properties
    public string LegalName { get => _legalName; set => SetProperty(ref _legalName, value); }
    public string TradeName { get => _tradeName; set => SetProperty(ref _tradeName, value); }
    public string RegistrationNumber { get => _registrationNumber; set => SetProperty(ref _registrationNumber, value); }
    public string TaxId { get => _taxId; set => SetProperty(ref _taxId, value); }
    public string PhoneNumber { get => _phoneNumber; set => SetProperty(ref _phoneNumber, value); }
    public string Email { get => _email; set => SetProperty(ref _email, value); }
    public string Address { get => _address; set => SetProperty(ref _address, value); }
    public string BankCardOrIban { get => _bankCardOrIban; set => SetProperty(ref _bankCardOrIban, value); }
    public bool CreateInitialRealAccount { get => _createInitialRealAccount; set => SetProperty(ref _createInitialRealAccount, value); }
    public string InitialRealAccountTitle { get => _initialRealAccountTitle; set => SetProperty(ref _initialRealAccountTitle, value); }
    public string InitialRealAccountBankName { get => _initialRealAccountBankName; set => SetProperty(ref _initialRealAccountBankName, value); }
    public string RegisterUsername { get => _registerUsername; set => SetProperty(ref _registerUsername, value); }
    public string RegisterPassword { get => _registerPassword; set => SetProperty(ref _registerPassword, value); }
    public string RegisterConfirmPassword { get => _registerConfirmPassword; set => SetProperty(ref _registerConfirmPassword, value); }

    // Login Properties
    public string LoginUsername { get => _loginUsername; set => SetProperty(ref _loginUsername, value); }
    public string LoginPassword { get => _loginPassword; set => SetProperty(ref _loginPassword, value); }

    public async Task InitializeAsync()
    {
        IsBusy = true;
        ErrorMessage = null;
        try
        {
            var isRegistered = await _authService.IsRegisteredAsync();
            IsRegistrationMode = !isRegistered;
            if (isRegistered)
                RegisteredInstitutionName = await _authService.GetRegisteredInstitutionNameAsync() ?? "صندوق قرض‌الحسنه";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task SubmitRegistrationAsync()
    {
        ErrorMessage = null;
        IsBusy = true;
        try
        {
            await _authService.RegisterOrganizationAsync(new OrganizationRegistrationRequest
            {
                LegalName = LegalName,
                TradeName = TradeName,
                RegistrationNumber = RegistrationNumber,
                TaxId = TaxId,
                PhoneNumber = PhoneNumber,
                Email = Email,
                Address = Address,
                ExternalBankCardOrIban = BankCardOrIban,
                CreateInitialRealAccount = CreateInitialRealAccount,
                InitialRealAccountTitle = InitialRealAccountTitle,
                InitialRealAccountBankName = InitialRealAccountBankName,
                Username = RegisterUsername,
                Password = RegisterPassword,
                ConfirmPassword = RegisterConfirmPassword
            });

            RegisterPassword = string.Empty;
            RegisterConfirmPassword = string.Empty;
            Authenticated?.Invoke();
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task SubmitLoginAsync()
    {
        ErrorMessage = null;
        if (string.IsNullOrWhiteSpace(LoginUsername) || string.IsNullOrEmpty(LoginPassword))
        {
            ErrorMessage = "لطفاً نام کاربری و رمز عبور را وارد کنید.";
            return;
        }

        IsBusy = true;
        try
        {
            var ok = await _authService.LoginAsync(LoginUsername, LoginPassword);
            if (!ok)
            {
                ErrorMessage = "نام کاربری یا رمز عبور نادرست است.";
                return;
            }

            LoginPassword = string.Empty;
            Authenticated?.Invoke();
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
