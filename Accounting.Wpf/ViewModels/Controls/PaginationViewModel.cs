using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Windows.Input;
using Accounting.Core.Models.Filtering;
using Accounting.Wpf.Mvvm;

namespace Accounting.Wpf.ViewModels.Controls;

public sealed class PaginationViewModel : ObservableObject
{
    private readonly Func<System.Threading.Tasks.Task> _onPageChanged;
    private int _pageNumber = 1;
    private int _pageSize = 25;
    private int _totalCount;
    private int _totalPages = 1;
    private string _jumpPageText = "1";

    public PaginationViewModel(Func<System.Threading.Tasks.Task> onPageChanged)
    {
        _onPageChanged = onPageChanged;

        FirstPageCommand = new AsyncRelayCommand(() => GoToPageAsync(1), () => PageNumber > 1);
        PreviousPageCommand = new AsyncRelayCommand(() => GoToPageAsync(PageNumber - 1), () => PageNumber > 1);
        NextPageCommand = new AsyncRelayCommand(() => GoToPageAsync(PageNumber + 1), () => PageNumber < TotalPages);
        LastPageCommand = new AsyncRelayCommand(() => GoToPageAsync(TotalPages), () => PageNumber < TotalPages);
        JumpToPageCommand = new AsyncRelayCommand(JumpToPageAsync);
    }

    public ObservableCollection<int> PageSizeOptions { get; } = new() { 15, 25, 50, 100 };

    public ICommand FirstPageCommand { get; }
    public ICommand PreviousPageCommand { get; }
    public ICommand NextPageCommand { get; }
    public ICommand LastPageCommand { get; }
    public ICommand JumpToPageCommand { get; }

    public int PageNumber
    {
        get => _pageNumber;
        private set
        {
            if (SetProperty(ref _pageNumber, value))
            {
                JumpPageText = value.ToString();
                OnPropertyChanged(nameof(RangeSummary));
            }
        }
    }

    public int PageSize
    {
        get => _pageSize;
        set
        {
            if (SetProperty(ref _pageSize, value))
            {
                _ = ResetAndReloadAsync();
            }
        }
    }

    public int TotalCount
    {
        get => _totalCount;
        private set
        {
            if (SetProperty(ref _totalCount, value))
                OnPropertyChanged(nameof(RangeSummary));
        }
    }

    public int TotalPages
    {
        get => _totalPages;
        private set => SetProperty(ref _totalPages, value);
    }

    public string JumpPageText
    {
        get => _jumpPageText;
        set => SetProperty(ref _jumpPageText, value);
    }

    public string RangeSummary
    {
        get
        {
            if (TotalCount == 0) return "نمایش ۰ از ۰ رکورد";
            var start = ((PageNumber - 1) * PageSize) + 1;
            var end = Math.Min(TotalCount, PageNumber * PageSize);
            return $"نمایش {start:N0} تا {end:N0} از مجموع {TotalCount:N0} رکورد";
        }
    }

    public void UpdateFromResult<T>(PagedResult<T> result)
    {
        TotalCount = result.TotalCount;
        TotalPages = result.TotalPages;
        PageNumber = result.PageNumber;
        RelayCommand.RaiseCanExecuteChanged();
    }

    public void ResetToFirstPage()
    {
        _pageNumber = 1;
        _jumpPageText = "1";
        OnPropertyChanged(nameof(PageNumber));
        OnPropertyChanged(nameof(JumpPageText));
    }

    private async System.Threading.Tasks.Task GoToPageAsync(int targetPage)
    {
        var clamped = Math.Clamp(targetPage, 1, Math.Max(1, TotalPages));
        if (clamped == PageNumber)
            return;

        PageNumber = clamped;
        await _onPageChanged();
    }

    private async System.Threading.Tasks.Task JumpToPageAsync()
    {
        if (int.TryParse(JumpPageText, out var parsed))
            await GoToPageAsync(parsed);
    }

    private async System.Threading.Tasks.Task ResetAndReloadAsync()
    {
        try
        {
            ResetToFirstPage();
            await _onPageChanged();
        }
        catch (Exception ex)
        {
            AsyncRelayCommand.GlobalUnhandledExceptionHandler?.Invoke(ex);
        }
    }
}
