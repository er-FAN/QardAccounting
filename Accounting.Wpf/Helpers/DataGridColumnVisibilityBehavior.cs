using System;
using System.Windows;
using System.Windows.Controls;
using Accounting.Wpf.Services;

namespace Accounting.Wpf.Helpers;

public static class DataGridColumnVisibilityBehavior
{
    public static readonly DependencyProperty TableKeyProperty =
        DependencyProperty.RegisterAttached(
            "TableKey",
            typeof(string),
            typeof(DataGridColumnVisibilityBehavior),
            new PropertyMetadata(null, OnTableKeyChanged));

    public static string? GetTableKey(DependencyObject obj) =>
        (string?)obj.GetValue(TableKeyProperty);

    public static void SetTableKey(DependencyObject obj, string? value) =>
        obj.SetValue(TableKeyProperty, value);

    private static void OnTableKeyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGrid grid)
            return;

        grid.Loaded -= Grid_Loaded;
        grid.Unloaded -= Grid_Unloaded;

        if (e.NewValue is string key && !string.IsNullOrWhiteSpace(key))
        {
            grid.Loaded += Grid_Loaded;
            grid.Unloaded += Grid_Unloaded;

            if (grid.IsLoaded)
            {
                Subscribe(grid);
                ApplyVisibility(grid, key);
            }
        }
    }

    private static void Grid_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not DataGrid grid) return;
        Subscribe(grid);
        var key = GetTableKey(grid);
        if (!string.IsNullOrWhiteSpace(key))
            ApplyVisibility(grid, key);
    }

    private static void Grid_Unloaded(object sender, RoutedEventArgs e)
    {
        if (sender is not DataGrid grid) return;
        Unsubscribe(grid);
    }

    private static void Subscribe(DataGrid grid)
    {
        var service = TableColumnPreferencesService.Current;
        if (service is null) return;

        if (grid.GetValue(SubscriptionHandlerProperty) is EventHandler existing)
        {
            service.PreferencesChanged -= existing;
        }

        EventHandler handler = (_, _) =>
        {
            grid.Dispatcher.Invoke(() =>
            {
                var key = GetTableKey(grid);
                if (!string.IsNullOrWhiteSpace(key))
                    ApplyVisibility(grid, key);
            });
        };

        grid.SetValue(SubscriptionHandlerProperty, handler);
        service.PreferencesChanged += handler;
    }

    private static void Unsubscribe(DataGrid grid)
    {
        var service = TableColumnPreferencesService.Current;
        if (service is null) return;

        if (grid.GetValue(SubscriptionHandlerProperty) is EventHandler existing)
        {
            service.PreferencesChanged -= existing;
            grid.ClearValue(SubscriptionHandlerProperty);
        }
    }

    private static void ApplyVisibility(DataGrid grid, string tableKey)
    {
        var service = TableColumnPreferencesService.Current;
        if (service is null) return;

        foreach (var column in grid.Columns)
        {
            var header = column.Header?.ToString();
            if (string.IsNullOrWhiteSpace(header)) continue;

            column.Visibility = service.IsColumnVisible(tableKey, header)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
    }

    private static readonly DependencyProperty SubscriptionHandlerProperty =
        DependencyProperty.RegisterAttached(
            "SubscriptionHandler",
            typeof(EventHandler),
            typeof(DataGridColumnVisibilityBehavior),
            new PropertyMetadata(null));
}
