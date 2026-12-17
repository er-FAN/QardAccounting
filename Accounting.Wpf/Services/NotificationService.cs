using System;
using System.Windows.Threading;
using Accounting.Wpf.Mvvm;

namespace Accounting.Wpf.Services;

public enum NotificationKind
{
    Info = 1,
    Success = 2,
    Warning = 3,
    Error = 4
}

public interface INotificationService
{
    string? Message { get; }
    NotificationKind Kind { get; }
    bool IsVisible { get; }

    void ShowSuccess(string message);
    void ShowError(string message);
    void ShowInfo(string message);
    void ShowWarning(string message);
    void Dismiss();
}

public sealed class NotificationService : ObservableObject, INotificationService
{
    private readonly DispatcherTimer _autoHideTimer;
    private string? _message;
    private NotificationKind _kind = NotificationKind.Info;
    private bool _isVisible;

    public NotificationService()
    {
        _autoHideTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(5)
        };
        _autoHideTimer.Tick += (_, _) => Dismiss();
    }

    public string? Message
    {
        get => _message;
        private set => SetProperty(ref _message, value);
    }

    public NotificationKind Kind
    {
        get => _kind;
        private set => SetProperty(ref _kind, value);
    }

    public bool IsVisible
    {
        get => _isVisible;
        private set => SetProperty(ref _isVisible, value);
    }

    public void ShowSuccess(string message) => Show(message, NotificationKind.Success, autoHide: true);
    public void ShowInfo(string message) => Show(message, NotificationKind.Info, autoHide: true);
    public void ShowWarning(string message) => Show(message, NotificationKind.Warning, autoHide: true);
    public void ShowError(string message) => Show(message, NotificationKind.Error, autoHide: false);

    public void Dismiss()
    {
        _autoHideTimer.Stop();
        IsVisible = false;
    }

    private void Show(string message, NotificationKind kind, bool autoHide)
    {
        _autoHideTimer.Stop();
        Message = message;
        Kind = kind;
        IsVisible = true;

        if (autoHide)
            _autoHideTimer.Start();
    }
}
