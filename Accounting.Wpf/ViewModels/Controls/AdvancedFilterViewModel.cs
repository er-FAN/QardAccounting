using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using Accounting.Core.Models.Filtering;
using Accounting.Wpf.Helpers;
using Accounting.Wpf.Mvvm;

namespace Accounting.Wpf.ViewModels.Controls;

public sealed record FilterChoiceItem(string Value, string Label);

public sealed class SelectableChoiceItem : ObservableObject
{
    private bool _isSelected;

    public SelectableChoiceItem(string value, string label)
    {
        Value = value;
        Label = label;
    }

    public string Value { get; }
    public string Label { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
}

public sealed record OperatorOption(FilterOperator Operator, string Label);

public sealed class FilterColumnDefinition
{
    public required string FieldName { get; init; }
    public required string DisplayLabel { get; init; }
    public required FilterDataType DataType { get; init; }
    public IReadOnlyList<FilterChoiceItem> Choices { get; init; } = Array.Empty<FilterChoiceItem>();
}

public sealed class ActiveFilterChip : ObservableObject
{
    public required ColumnFilter Filter { get; init; }
    public string Label => Filter.DisplayLabel;
    public string Summary => Filter.DisplaySummary;
}

public sealed class AdvancedFilterViewModel : ObservableObject
{
    private readonly Func<System.Threading.Tasks.Task> _onQueryChanged;
    private string? _quickSearch;
    private bool _isBuilderExpanded;
    private FilterColumnDefinition? _selectedColumn;
    private OperatorOption? _selectedOperator;
    private string? _textValue;
    private string? _numericFromText;
    private string? _numericToText;
    private string? _dateFromText;
    private string? _dateToText;
    private bool _boolValue = true;
    private string? _validationError;

    public AdvancedFilterViewModel(
        IReadOnlyList<FilterColumnDefinition> columns,
        Func<System.Threading.Tasks.Task> onQueryChanged)
    {
        Columns = new ObservableCollection<FilterColumnDefinition>(columns);
        _onQueryChanged = onQueryChanged;

        ApplyQuickSearchCommand = new AsyncRelayCommand(() => _onQueryChanged());
        ToggleBuilderCommand = new RelayCommand(() => IsBuilderExpanded = !IsBuilderExpanded);
        AddFilterCommand = new AsyncRelayCommand(AddFilterAsync);
        RemoveFilterCommand = new AsyncRelayCommand(RemoveFilterAsync);
        ClearAllFiltersCommand = new AsyncRelayCommand(ClearAllAsync, () => ActiveChips.Count > 0 || !string.IsNullOrWhiteSpace(QuickSearch));
        ApplyDatePresetCommand = new RelayCommand(param => ApplyDatePreset(param?.ToString()));

        SelectedColumn = Columns.FirstOrDefault();
    }

    public ObservableCollection<FilterColumnDefinition> Columns { get; }
    public ObservableCollection<OperatorOption> AvailableOperators { get; } = new();
    public ObservableCollection<SelectableChoiceItem> ChoiceOptions { get; } = new();
    public ObservableCollection<ActiveFilterChip> ActiveChips { get; } = new();

    public ICommand ApplyQuickSearchCommand { get; }
    public ICommand ToggleBuilderCommand { get; }
    public ICommand AddFilterCommand { get; }
    public ICommand RemoveFilterCommand { get; }
    public ICommand ClearAllFiltersCommand { get; }
    public ICommand ApplyDatePresetCommand { get; }

    public string? QuickSearch
    {
        get => _quickSearch;
        set => SetProperty(ref _quickSearch, value);
    }

    public bool IsBuilderExpanded
    {
        get => _isBuilderExpanded;
        set => SetProperty(ref _isBuilderExpanded, value);
    }

    public FilterColumnDefinition? SelectedColumn
    {
        get => _selectedColumn;
        set
        {
            if (SetProperty(ref _selectedColumn, value))
            {
                RebuildColumnInputs();
            }
        }
    }

    public OperatorOption? SelectedOperator
    {
        get => _selectedOperator;
        set
        {
            if (SetProperty(ref _selectedOperator, value))
            {
                OnPropertyChanged(nameof(IsBetweenOperator));
                OnPropertyChanged(nameof(RequiresValueInput));
            }
        }
    }

    public bool IsTextColumn => SelectedColumn?.DataType == FilterDataType.Text;
    public bool IsNumericColumn => SelectedColumn?.DataType == FilterDataType.Numeric;
    public bool IsDateColumn => SelectedColumn?.DataType == FilterDataType.Date;
    public bool IsSelectionColumn => SelectedColumn?.DataType == FilterDataType.Selection;
    public bool IsBooleanColumn => SelectedColumn?.DataType == FilterDataType.Boolean;
    public bool IsBetweenOperator => SelectedOperator?.Operator == FilterOperator.Between;
    public bool RequiresValueInput =>
        SelectedOperator?.Operator is not (FilterOperator.IsEmpty or FilterOperator.IsNotEmpty);

    public string? TextValue
    {
        get => _textValue;
        set => SetProperty(ref _textValue, value);
    }

    public string? NumericFromText
    {
        get => _numericFromText;
        set => SetProperty(ref _numericFromText, value);
    }

    public string? NumericToText
    {
        get => _numericToText;
        set => SetProperty(ref _numericToText, value);
    }

    public string? DateFromText
    {
        get => _dateFromText;
        set => SetProperty(ref _dateFromText, value);
    }

    public string? DateToText
    {
        get => _dateToText;
        set => SetProperty(ref _dateToText, value);
    }

    public bool BoolValue
    {
        get => _boolValue;
        set => SetProperty(ref _boolValue, value);
    }

    public string? ValidationError
    {
        get => _validationError;
        set => SetProperty(ref _validationError, value);
    }

    public List<ColumnFilter> BuildColumnFilters() =>
        ActiveChips.Select(c => c.Filter).ToList();

    public IReadOnlyList<string> GetActiveSummaries()
    {
        var list = ActiveChips.Select(c => $"{c.Label}: {c.Summary}").ToList();
        if (!string.IsNullOrWhiteSpace(QuickSearch))
            list.Insert(0, $"جستجو: {QuickSearch.Trim()}");
        return list;
    }

    private void RebuildColumnInputs()
    {
        ValidationError = null;
        AvailableOperators.Clear();
        ChoiceOptions.Clear();
        TextValue = null;
        NumericFromText = null;
        NumericToText = null;
        DateFromText = null;
        DateToText = null;

        if (SelectedColumn is null)
            return;

        switch (SelectedColumn.DataType)
        {
            case FilterDataType.Text:
                AvailableOperators.Add(new(FilterOperator.Contains, "شامل باشد"));
                AvailableOperators.Add(new(FilterOperator.Equals, "برابر باشد با"));
                AvailableOperators.Add(new(FilterOperator.StartsWith, "شروع شود با"));
                AvailableOperators.Add(new(FilterOperator.EndsWith, "پایان یابد با"));
                AvailableOperators.Add(new(FilterOperator.IsEmpty, "خالی باشد"));
                AvailableOperators.Add(new(FilterOperator.IsNotEmpty, "خالی نباشد"));
                break;

            case FilterDataType.Numeric:
                AvailableOperators.Add(new(FilterOperator.Between, "بین دو مقدار (از ... تا ...)"));
                AvailableOperators.Add(new(FilterOperator.GreaterThanOrEqual, "بزرگ‌تر یا مساوی (≥)"));
                AvailableOperators.Add(new(FilterOperator.LessThanOrEqual, "کوچک‌تر یا مساوی (≤)"));
                AvailableOperators.Add(new(FilterOperator.Equals, "برابر با (=)"));
                break;

            case FilterDataType.Date:
                AvailableOperators.Add(new(FilterOperator.Between, "بازه تاریخی (از ... تا ...)"));
                AvailableOperators.Add(new(FilterOperator.GreaterThanOrEqual, "از تاریخ به بعد (≥)"));
                AvailableOperators.Add(new(FilterOperator.LessThanOrEqual, "تا تاریخ (≤)"));
                AvailableOperators.Add(new(FilterOperator.Equals, "دقیقاً در تاریخ"));
                break;

            case FilterDataType.Selection:
                AvailableOperators.Add(new(FilterOperator.In, "انتخاب چندگانه"));
                foreach (var choice in SelectedColumn.Choices)
                    ChoiceOptions.Add(new SelectableChoiceItem(choice.Value, choice.Label));
                break;

            case FilterDataType.Boolean:
                AvailableOperators.Add(new(FilterOperator.Equals, "وضعیت"));
                break;
        }

        SelectedOperator = AvailableOperators.FirstOrDefault();

        OnPropertyChanged(nameof(IsTextColumn));
        OnPropertyChanged(nameof(IsNumericColumn));
        OnPropertyChanged(nameof(IsDateColumn));
        OnPropertyChanged(nameof(IsSelectionColumn));
        OnPropertyChanged(nameof(IsBooleanColumn));
    }

    private void ApplyDatePreset(string? presetKey)
    {
        if (string.IsNullOrWhiteSpace(presetKey))
            return;

        var (fromUtc, toUtc) = PersianDateHelper.GetPresetRangeUtc(presetKey);
        var betweenOp = AvailableOperators.FirstOrDefault(o => o.Operator == FilterOperator.Between);
        if (betweenOp != null)
            SelectedOperator = betweenOp;

        DateFromText = PersianDateHelper.ToPersianDate(fromUtc);
        DateToText = PersianDateHelper.ToPersianDate(toUtc);
        ValidationError = null;
    }

    private async System.Threading.Tasks.Task AddFilterAsync()
    {
        ValidationError = null;
        if (SelectedColumn is null || SelectedOperator is null)
            return;

        var filter = new ColumnFilter
        {
            FieldName = SelectedColumn.FieldName,
            DisplayLabel = SelectedColumn.DisplayLabel,
            DataType = SelectedColumn.DataType,
            Operator = SelectedOperator.Operator
        };

        switch (SelectedColumn.DataType)
        {
            case FilterDataType.Text:
                if (RequiresValueInput && string.IsNullOrWhiteSpace(TextValue))
                {
                    ValidationError = "لطفاً مقدار متنی فیلتر را وارد کنید.";
                    return;
                }
                filter.TextValue = TextValue?.Trim();
                filter.DisplaySummary = SelectedOperator.Operator switch
                {
                    FilterOperator.IsEmpty => "خالی",
                    FilterOperator.IsNotEmpty => "غیرخالی",
                    _ => $"{SelectedOperator.Label} «{filter.TextValue}»"
                };
                break;

            case FilterDataType.Numeric:
                decimal? fromNum = null;
                decimal? toNum = null;

                if (!string.IsNullOrWhiteSpace(NumericFromText))
                {
                    if (!CurrencyFormatHelper.TryParseAmount(NumericFromText, out var parsedFrom))
                    {
                        ValidationError = "مقدار عددی اول نامعتبر است.";
                        return;
                    }
                    fromNum = parsedFrom;
                }

                if (!string.IsNullOrWhiteSpace(NumericToText))
                {
                    if (!CurrencyFormatHelper.TryParseAmount(NumericToText, out var parsedTo))
                    {
                        ValidationError = "مقدار عددی دوم نامعتبر است.";
                        return;
                    }
                    toNum = parsedTo;
                }

                if (SelectedOperator.Operator == FilterOperator.Between && fromNum is null && toNum is null)
                {
                    ValidationError = "حداقل یکی از مقادیر از/تا را وارد کنید.";
                    return;
                }
                if (SelectedOperator.Operator == FilterOperator.LessThanOrEqual && toNum is null && fromNum.HasValue)
                {
                    toNum = fromNum;
                    fromNum = null;
                }
                if (SelectedOperator.Operator is FilterOperator.Equals or FilterOperator.GreaterThanOrEqual && fromNum is null)
                {
                    ValidationError = "لطفاً مبلغ یا عدد مورد نظر را وارد کنید.";
                    return;
                }

                filter.NumericFrom = fromNum;
                filter.NumericTo = toNum;
                filter.DisplaySummary = SelectedOperator.Operator switch
                {
                    FilterOperator.Between => $"از {(fromNum.HasValue ? CurrencyFormatHelper.FormatRial(fromNum.Value) : "۰")} تا {(toNum.HasValue ? CurrencyFormatHelper.FormatRial(toNum.Value) : "∞")}",
                    FilterOperator.GreaterThanOrEqual => $"≥ {CurrencyFormatHelper.FormatRial(fromNum!.Value)}",
                    FilterOperator.LessThanOrEqual => $"≤ {CurrencyFormatHelper.FormatRial(toNum!.Value)}",
                    _ => $"= {CurrencyFormatHelper.FormatRial(fromNum!.Value)}"
                };
                break;

            case FilterDataType.Date:
                DateTime? fromUtc = null;
                DateTime? toUtc = null;

                if (!string.IsNullOrWhiteSpace(DateFromText))
                {
                    if (!PersianDateHelper.TryParseFlexibleDateToUtc(DateFromText, endOfDay: false, out var parsedFrom))
                    {
                        ValidationError = "فرمت تاریخ شروع معتبر نیست (مثال: 1405/09/26).";
                        return;
                    }
                    fromUtc = parsedFrom;
                }

                if (!string.IsNullOrWhiteSpace(DateToText))
                {
                    if (!PersianDateHelper.TryParseFlexibleDateToUtc(DateToText, endOfDay: true, out var parsedTo))
                    {
                        ValidationError = "فرمت تاریخ پایان معتبر نیست (مثال: 1405/09/30).";
                        return;
                    }
                    toUtc = parsedTo;
                }

                if (SelectedOperator.Operator == FilterOperator.Between && fromUtc is null && toUtc is null)
                {
                    ValidationError = "حداقل یک تاریخ شروع یا پایان وارد کنید.";
                    return;
                }
                if (SelectedOperator.Operator == FilterOperator.LessThanOrEqual && toUtc is null && fromUtc.HasValue)
                {
                    if (PersianDateHelper.TryParseFlexibleDateToUtc(DateFromText, endOfDay: true, out var endUtc))
                        toUtc = endUtc;
                    fromUtc = null;
                }
                if (SelectedOperator.Operator is FilterOperator.Equals or FilterOperator.GreaterThanOrEqual && fromUtc is null)
                {
                    ValidationError = "لطفاً تاریخ را با فرمت 1405/09/26 وارد کنید.";
                    return;
                }

                filter.DateFromUtc = fromUtc;
                filter.DateToUtc = toUtc;
                filter.DisplaySummary = SelectedOperator.Operator switch
                {
                    FilterOperator.Between => $"از {DateFromText ?? "..."} تا {DateToText ?? "..."}",
                    FilterOperator.GreaterThanOrEqual => $"از {DateFromText} به بعد",
                    FilterOperator.LessThanOrEqual => $"تا {DateToText ?? DateFromText}",
                    _ => $"تاریخ {DateFromText}"
                };
                break;

            case FilterDataType.Selection:
                var selected = ChoiceOptions.Where(c => c.IsSelected).ToList();
                if (selected.Count == 0)
                {
                    ValidationError = "حداقل یک گزینه را تیک بزنید.";
                    return;
                }
                filter.SelectedValues = selected.Select(c => c.Value).ToList();
                filter.DisplaySummary = string.Join("، ", selected.Select(c => c.Label));
                break;

            case FilterDataType.Boolean:
                filter.BoolValue = BoolValue;
                filter.DisplaySummary = BoolValue ? "فعال / بله" : "غیرفعال / خیر";
                break;
        }

        // Replace existing filter for same field & operator if desired, or allow combining
        ActiveChips.Add(new ActiveFilterChip { Filter = filter });
        IsBuilderExpanded = false;
        RelayCommand.RaiseCanExecuteChanged();
        await _onQueryChanged();
    }

    private async System.Threading.Tasks.Task RemoveFilterAsync(object? parameter)
    {
        if (parameter is ActiveFilterChip chip)
        {
            ActiveChips.Remove(chip);
            RelayCommand.RaiseCanExecuteChanged();
            await _onQueryChanged();
        }
    }

    private async System.Threading.Tasks.Task ClearAllAsync()
    {
        ActiveChips.Clear();
        QuickSearch = string.Empty;
        ValidationError = null;
        RelayCommand.RaiseCanExecuteChanged();
        await _onQueryChanged();
    }
}
