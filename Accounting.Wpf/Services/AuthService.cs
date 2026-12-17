using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Accounting.Core.Models;
using Accounting.Core.Services;

namespace Accounting.Wpf.Services;

public sealed class OrganizationRegistrationRequest
{
    public string LegalName { get; init; } = string.Empty;
    public string? TradeName { get; init; }
    public string? RegistrationNumber { get; init; }
    public string? TaxId { get; init; }
    public string? PhoneNumber { get; init; }
    public string? Email { get; init; }
    public string? Address { get; init; }
    public string? ExternalBankCardOrIban { get; init; }
    public bool CreateInitialRealAccount { get; init; }
    public string? InitialRealAccountTitle { get; init; }
    public string? InitialRealAccountBankName { get; init; }
    public string Username { get; init; } = string.Empty;
    public string Password { get; init; } = string.Empty;
    public string ConfirmPassword { get; init; } = string.Empty;
}

public sealed class AuthConfig
{
    public Guid FundPartyId { get; init; }
    public string InstitutionName { get; init; } = string.Empty;
    public string Username { get; init; } = string.Empty;
    public string PasswordHashBase64 { get; init; } = string.Empty;
    public string SaltBase64 { get; init; } = string.Empty;
    public DateTime RegisteredAtUtc { get; init; }
}

public interface IAuthService
{
    Task<bool> IsRegisteredAsync(CancellationToken cancellationToken = default);
    Task<string?> GetRegisteredInstitutionNameAsync(CancellationToken cancellationToken = default);
    Task<string?> GetCurrentUsernameAsync(CancellationToken cancellationToken = default);
    Task<AuthConfig> RegisterOrganizationAsync(OrganizationRegistrationRequest request, CancellationToken cancellationToken = default);
    Task<bool> LoginAsync(string username, string password, CancellationToken cancellationToken = default);
    Task<AuthConfig> UpdateCredentialsAsync(
        string currentPassword,
        string newUsername,
        string? newPassword,
        string? confirmNewPassword,
        CancellationToken cancellationToken = default);
}

public sealed class AuthService : IAuthService
{
    private const int SaltSize = 16;
    private const int HashSize = 32;
    private const int Iterations = 100_000;

    private readonly IPartyService _partyService;
    private readonly IVirtualAccountService _virtualAccountService;
    private readonly IRealAccountService _realAccountService;
    private readonly IFundContextService _fundContext;
    private readonly string _authFilePath;

    public AuthService(
        IPartyService partyService,
        IVirtualAccountService virtualAccountService,
        IRealAccountService realAccountService,
        IFundContextService fundContext,
        string authFilePath)
    {
        _partyService = partyService;
        _virtualAccountService = virtualAccountService;
        _realAccountService = realAccountService;
        _fundContext = fundContext;
        _authFilePath = authFilePath;
    }

    public async Task<bool> IsRegisteredAsync(CancellationToken cancellationToken = default)
    {
        var config = await ReadConfigAsync(cancellationToken);
        if (config is null || config.FundPartyId == Guid.Empty)
            return false;

        var party = await _partyService.GetByIdAsync(config.FundPartyId, cancellationToken);
        return party is not null && party.PartyType == PartyType.Organization && party.IsActive;
    }

    public async Task<string?> GetRegisteredInstitutionNameAsync(CancellationToken cancellationToken = default)
    {
        var config = await ReadConfigAsync(cancellationToken);
        if (config is null)
            return null;

        var party = await _partyService.GetByIdAsync(config.FundPartyId, cancellationToken);
        return party?.Organization?.LegalName ?? config.InstitutionName;
    }

    public async Task<string?> GetCurrentUsernameAsync(CancellationToken cancellationToken = default)
    {
        var config = await ReadConfigAsync(cancellationToken);
        return config?.Username;
    }

    public async Task<AuthConfig> RegisterOrganizationAsync(
        OrganizationRegistrationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.LegalName))
            throw new ArgumentException("نام قانونی موسسه / صندوق الزامی است.", nameof(request));

        if (string.IsNullOrWhiteSpace(request.Username) || request.Username.Trim().Length < 3)
            throw new ArgumentException("نام کاربری باید حداقل ۳ کاراکتر باشد.", nameof(request));

        if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 6)
            throw new ArgumentException("رمز عبور باید حداقل ۶ کاراکتر باشد.", nameof(request));

        if (!string.Equals(request.Password, request.ConfirmPassword, StringComparison.Ordinal))
            throw new ArgumentException("رمز عبور و تکرار آن با یکدیگر مطابقت ندارند.", nameof(request));

        var organization = new OrganizationProfile
        {
            LegalName = request.LegalName,
            TradeName = request.TradeName,
            RegistrationNumber = request.RegistrationNumber,
            TaxId = request.TaxId,
            PhoneNumber = request.PhoneNumber,
            Email = request.Email,
            Address = request.Address,
            ExternalBankCardOrIban = request.ExternalBankCardOrIban
        };

        var party = await _partyService.CreateOrganizationAsync(organization, cancellationToken: cancellationToken);

        // Initialize empty fund-wide singleton virtual accounts so ledger operations are ready without any demo data
        await _virtualAccountService.GetOrCreateSingletonAsync(VirtualAccountType.UnallocatedHolding, cancellationToken);
        await _virtualAccountService.GetOrCreateSingletonAsync(VirtualAccountType.FundGeneralPool, cancellationToken);
        await _virtualAccountService.GetOrCreateSingletonAsync(VirtualAccountType.MembershipFees, cancellationToken);
        await _virtualAccountService.GetOrCreateSingletonAsync(VirtualAccountType.LoanInstallments, cancellationToken);
        await _virtualAccountService.GetOrCreateSingletonAsync(VirtualAccountType.OverpaymentRefundHolding, cancellationToken);

        if (request.CreateInitialRealAccount && !string.IsNullOrWhiteSpace(request.InitialRealAccountTitle))
        {
            await _realAccountService.CreateAsync(new RealAccount
            {
                Title = request.InitialRealAccountTitle,
                BankName = request.InitialRealAccountBankName,
                AccountOrCardNumber = request.ExternalBankCardOrIban
            }, cancellationToken);
        }

        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = HashPassword(request.Password, salt);

        var config = new AuthConfig
        {
            FundPartyId = party.Id,
            InstitutionName = party.Organization?.LegalName ?? request.LegalName.Trim(),
            Username = request.Username.Trim(),
            PasswordHashBase64 = Convert.ToBase64String(hash),
            SaltBase64 = Convert.ToBase64String(salt),
            RegisteredAtUtc = DateTime.UtcNow
        };

        var dir = Path.GetDirectoryName(_authFilePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var json = JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(_authFilePath, json, cancellationToken);

        _fundContext.SetActiveFundParty(party);
        return config;
    }

    public async Task<bool> LoginAsync(
        string username,
        string password,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
            return false;

        var config = await ReadConfigAsync(cancellationToken);
        if (config is null)
            return false;

        if (!string.Equals(username.Trim(), config.Username, StringComparison.OrdinalIgnoreCase))
            return false;

        var salt = Convert.FromBase64String(config.SaltBase64);
        var expectedHash = Convert.FromBase64String(config.PasswordHashBase64);
        var actualHash = HashPassword(password, salt);

        if (!CryptographicOperations.FixedTimeEquals(actualHash, expectedHash))
            return false;

        var party = await _partyService.GetByIdAsync(config.FundPartyId, cancellationToken);
        if (party is null || !party.IsActive)
            return false;

        _fundContext.SetActiveFundParty(party);
        return true;
    }

    public async Task<AuthConfig> UpdateCredentialsAsync(
        string currentPassword,
        string newUsername,
        string? newPassword,
        string? confirmNewPassword,
        CancellationToken cancellationToken = default)
    {
        var config = await ReadConfigAsync(cancellationToken);
        if (config is null)
            throw new InvalidOperationException("اطلاعات حساب کاربری سیستم یافت نشد.");

        if (string.IsNullOrEmpty(currentPassword))
            throw new ArgumentException("برای اعمال تغییر، وارد کردن رمز عبور فعلی الزامی است.", nameof(currentPassword));

        var existingSalt = Convert.FromBase64String(config.SaltBase64);
        var expectedHash = Convert.FromBase64String(config.PasswordHashBase64);
        var providedCurrentHash = HashPassword(currentPassword, existingSalt);

        if (!CryptographicOperations.FixedTimeEquals(providedCurrentHash, expectedHash))
            throw new InvalidOperationException("رمز عبور فعلی نادرست است.");

        var normalizedUsername = (newUsername ?? string.Empty).Trim();
        if (normalizedUsername.Length < 3)
            throw new ArgumentException("نام کاربری جدید باید حداقل ۳ کاراکتر باشد.", nameof(newUsername));

        var hasNewPassword = !string.IsNullOrEmpty(newPassword) || !string.IsNullOrEmpty(confirmNewPassword);
        var nextSaltBase64 = config.SaltBase64;
        var nextHashBase64 = config.PasswordHashBase64;

        if (hasNewPassword)
        {
            if (string.IsNullOrEmpty(newPassword) || newPassword.Length < 6)
                throw new ArgumentException("رمز عبور جدید باید حداقل ۶ کاراکتر باشد.", nameof(newPassword));

            if (!string.Equals(newPassword, confirmNewPassword, StringComparison.Ordinal))
                throw new ArgumentException("رمز عبور جدید و تکرار آن با یکدیگر مطابقت ندارند.", nameof(confirmNewPassword));

            var newSalt = RandomNumberGenerator.GetBytes(SaltSize);
            var newHash = HashPassword(newPassword, newSalt);
            nextSaltBase64 = Convert.ToBase64String(newSalt);
            nextHashBase64 = Convert.ToBase64String(newHash);
        }

        var updatedConfig = new AuthConfig
        {
            FundPartyId = config.FundPartyId,
            InstitutionName = config.InstitutionName,
            Username = normalizedUsername,
            PasswordHashBase64 = nextHashBase64,
            SaltBase64 = nextSaltBase64,
            RegisteredAtUtc = config.RegisteredAtUtc
        };

        var dir = Path.GetDirectoryName(_authFilePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var json = JsonSerializer.Serialize(updatedConfig, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(_authFilePath, json, cancellationToken);

        return updatedConfig;
    }

    private async Task<AuthConfig?> ReadConfigAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_authFilePath))
            return null;

        try
        {
            var json = await File.ReadAllTextAsync(_authFilePath, cancellationToken);
            return JsonSerializer.Deserialize<AuthConfig>(json);
        }
        catch
        {
            return null;
        }
    }

    private static byte[] HashPassword(string password, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, HashSize);
}
