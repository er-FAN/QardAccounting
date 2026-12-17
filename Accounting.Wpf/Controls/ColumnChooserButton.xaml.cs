using System;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using Accounting.Wpf.Mvvm;
using Accounting.Wpf.Services;

namespace Accounting.Wpf.Controls;

public partial class ColumnChooserButton : UserControl
{
    public static readonly DependencyProperty TableKeyProperty =
        DependencyProperty.Register(
            nameof(TableKey),
            typeof(string),
            typeof(ColumnChooserButton),
            new PropertyMetadata(string.Empty, OnTableKeyChanged));

    private readonly ObservableCollection<ColumnPopupItem> _items = new();
    private bool _isRefreshing;

    public ColumnChooserButton()
    {
        InitializeComponent();
        ColumnsItemsControl.ItemsSource = _items;
        Loaded += ColumnChooserButton_Loaded;
        Unloaded += ColumnChooserButton_Unloaded;
    }

    public string TableKey
    {
        get => (string)GetValue(TableKeyProperty);
        set => SetValue(TableKeyProperty, value);
    }

    private static void OnTableKeyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ColumnChooserButton control)
            control.RefreshCountAndItems();
    }

    private void ColumnChooserButton_Loaded(object sender, RoutedEventArgs e)
    {
        var service = TableColumnPreferencesService.Current;
        if (service is not null)
        {
            service.PreferencesChanged -= Service_PreferencesChanged;
            service.PreferencesChanged += Service_PreferencesChanged;
        }
        RefreshCountAndItems();
    }

    private void ColumnChooserButton_Unloaded(object sender, RoutedEventArgs e)
    {
        var service = TableColumnPreferencesService.Current;
        if (service is not null)
            service.PreferencesChanged -= Service_PreferencesChanged;
    }

    private void Service_PreferencesChanged(object? sender, EventArgs e)
    {
        Dispatcher.Invoke(RefreshCountAndItems);
    }

    private void ToggleChooserButton_Click(object sender, RoutedEventArgs e)
    {
        ColumnsPopup.IsOpen = !ColumnsPopup.IsOpen;
    }

    private void ColumnsPopup_Opened(object? sender, EventArgs e)
    {
        RefreshCountAndItems();
    }

    private void ColumnCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (_isRefreshing) return;
        var service = TableColumnPreferencesService.Current;
        if (service is null || string.IsNullOrWhiteSpace(TableKey)) return;

        if (sender is CheckBox { DataContext: ColumnPopupItem item })
        {
            var desired = item.IsVisible;
            service.SetColumnVisible(TableKey, item.Header, desired, save: true);

            // Sync back in case the last remaining visible column could not be unchecked
            var actual = service.IsColumnVisible(TableKey, item.Header);
            if (actual != desired)
            {
                _isRefreshing = true;
                item.IsVisible = actual;
                _isRefreshing = false;
            }
        }
    }

    private void SummaryPresetButton_Click(object sender, RoutedEventArgs e)
    {
        var service = TableColumnPreferencesService.Current;
        if (service is null || string.IsNullOrWhiteSpace(TableKey)) return;
        service.ApplyRecommendedSummaryPreset(TableKey, save: true);
    }

    private void ShowAllButton_Click(object sender, RoutedEventArgs e)
    {
        var service = TableColumnPreferencesService.Current;
        if (service is null || string.IsNullOrWhiteSpace(TableKey)) return;
        service.ShowAllColumns(TableKey, save: true);
    }

    private void RefreshCountAndItems()
    {
        var service = TableColumnPreferencesService.Current;
        if (service is null || string.IsNullOrWhiteSpace(TableKey))
        {
            CountTextBlock.Text = string.Empty;
            return;
        }

        var def = service.GetTableDefinition(TableKey);
        if (def is null)
        {
            CountTextBlock.Text = string.Empty;
            return;
        }

        var visibleCount = service.GetVisibleColumnCount(TableKey);
        CountTextBlock.Text = $"({visibleCount}/{def.Columns.Count})";
        TableTitleTextBlock.Text = $"ستون‌های {def.DisplayName}";

        _isRefreshing = true;
        try
        {
            _items.Clear();
            foreach (var col in def.Columns)
            {
                _items.Add(new ColumnPopupItem(
                    col.Header,
                    col.IsRecommendedSummary,
                    service.IsColumnVisible(TableKey, col.Header)));
            }
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    private sealed class ColumnPopupItem : ObservableObject
    {
        private bool _isVisible;

        public ColumnPopupItem(string header, bool isRecommendedSummary, bool isVisible)
        {
            Header = header;
            IsRecommendedSummary = isRecommendedSummary;
            _isVisible = isVisible;
        }

        public string Header { get; }
        public bool IsRecommendedSummary { get; }

        public bool IsVisible
        {
            get => _isVisible;
            set => SetProperty(ref _isVisible, value);
        }
    }
}
