using System;
using System.IO;
using System.Windows;
using Accounting.Core;
using Accounting.Core.Data;
using Accounting.Core.Services;
using Accounting.Wpf.Services;
using Accounting.Wpf.ViewModels;
using Accounting.Wpf.Views;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Accounting.Wpf;

public partial class App : Application
{
    private ServiceProvider? _serviceProvider;
    private static readonly string CrashLogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "QardAccounting",
        "crash.log");

    public App()
    {
        DispatcherUnhandledException += (_, args) =>
        {
            LogException("DispatcherUnhandledException", args.Exception);
            ShowErrorDialog("خطای غیرمنتظره در رابط کاربری", args.Exception);
            args.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            var ex = args.ExceptionObject as Exception;
            LogException("AppDomain.UnhandledException", ex);
            if (args.IsTerminating)
                ShowErrorDialog("خطای بحرانی برنامه", ex);
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            LogException("TaskScheduler.UnobservedTaskException", args.Exception);
            args.SetObserved();
        };
    }

    public static void LogException(string source, Exception? ex)
    {
        try
        {
            var dir = Path.GetDirectoryName(CrashLogPath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);

            var entry = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{source}]\n{ex}\n----------------------------------------\n";
            File.AppendAllText(CrashLogPath, entry);
        }
        catch
        {
            // Ignore logging failures
        }
    }

    private static void ShowErrorDialog(string title, Exception? ex)
    {
        try
        {
            var msg = ex?.InnerException?.Message ?? ex?.Message ?? "خطای ناشناخته رخ داد.";
            MessageBox.Show(
                $"{msg}\n\nجزئیات فنی در فایل زیر ذخیره شد:\n{CrashLogPath}",
                title,
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        catch
        {
            // Ignore UI dialog errors during shutdown
        }
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        try
        {
            // Keep WPF alive while AuthWindow closes and before MainWindow is created
            ShutdownMode = ShutdownMode.OnExplicitShutdown;

            var appDataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "QardAccounting");
            Directory.CreateDirectory(appDataDir);

            var dbPath = Path.Combine(appDataDir, "qard_accounting.db");
            var authFilePath = Path.Combine(appDataDir, "auth.json");
            var columnPrefsPath = Path.Combine(appDataDir, "table_columns.json");

            var services = new ServiceCollection();

            // Register Accounting.Core (DbContext, Repositories, UnitOfWork, Domain Services, Query Service)
            services.AddAccountingCore(dbPath);

            // WPF Application Services
            services.AddSingleton<ITableColumnPreferencesService>(_ => new TableColumnPreferencesService(columnPrefsPath));
            services.AddSingleton<INotificationService, NotificationService>();
            services.AddSingleton<IReportExportService, ReportExportService>();
            services.AddScoped<IFundContextService>(sp =>
                new FundContextService(sp.GetRequiredService<IPartyService>(), dbPath));
            services.AddScoped<IAuthService>(sp =>
                new AuthService(
                    sp.GetRequiredService<IPartyService>(),
                    sp.GetRequiredService<IVirtualAccountService>(),
                    sp.GetRequiredService<IRealAccountService>(),
                    sp.GetRequiredService<IFundContextService>(),
                    authFilePath));

            // Auth ViewModel & Window
            services.AddTransient<AuthViewModel>();
            services.AddTransient<AuthWindow>();

            // Main Workspace ViewModels & Window
            services.AddTransient<Func<Action<int>, DashboardViewModel>>(sp =>
                navigate => new DashboardViewModel(
                    sp.GetRequiredService<IAccountingQueryService>(),
                    sp.GetRequiredService<IScheduledTaskService>(),
                    sp.GetRequiredService<INotificationService>(),
                    navigate));
            services.AddTransient<MembersAndAccountsViewModel>();
            services.AddTransient<LoansAndInstallmentsViewModel>();
            services.AddTransient<MembershipFeesViewModel>();
            services.AddTransient<AccountingDocumentsViewModel>();
            services.AddTransient<ReportsAndSettingsViewModel>();
            services.AddTransient<AccountsManagementViewModel>();
            services.AddTransient<SmsPanelViewModel>();
            services.AddSingleton<MainWindowViewModel>();
            services.AddSingleton<MainWindow>();

            _serviceProvider = services.BuildServiceProvider();

            var notificationService = _serviceProvider.GetRequiredService<INotificationService>();
            Mvvm.AsyncRelayCommand.GlobalUnhandledExceptionHandler = ex =>
            {
                LogException("AsyncRelayCommand", ex);
                notificationService.ShowError(ex.InnerException?.Message ?? ex.Message);
            };

            // Eagerly initialize column visibility preferences so DataGrids load saved columns immediately
            _ = _serviceProvider.GetRequiredService<ITableColumnPreferencesService>();

            // Apply EF Core SQLite migrations cleanly (zero demo/seed data)
            try
            {
                await using var scope = _serviceProvider.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();
                await db.Database.MigrateAsync();
            }
            catch (Exception ex)
            {
                LogException("Database.MigrateAsync", ex);
                MessageBox.Show(
                    $"خطا در راه‌اندازی پایگاه داده صندوق:\n{ex.Message}",
                    "خطای راه‌اندازی",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                Shutdown(-1);
                return;
            }

            // Show First-Run Institution Registration or Login Window
            var authWindow = _serviceProvider.GetRequiredService<AuthWindow>();
            var authenticated = authWindow.ShowDialog() == true;
            if (!authenticated)
            {
                Shutdown(0);
                return;
            }

            var mainWindow = _serviceProvider.GetRequiredService<MainWindow>();
            MainWindow = mainWindow;
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            mainWindow.Show();
        }
        catch (Exception ex)
        {
            LogException("OnStartup", ex);
            ShowErrorDialog("خطا در شروع برنامه", ex);
            Shutdown(-1);
        }
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        try
        {
            if (_serviceProvider is not null)
                await _serviceProvider.DisposeAsync();
        }
        catch (Exception ex)
        {
            LogException("OnExit", ex);
        }
        finally
        {
            base.OnExit(e);
        }
    }
}
