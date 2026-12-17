using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Accounting.Core.Models.Filtering;

namespace Accounting.Wpf.Helpers;

public sealed record SortRequestArgs(string FieldName, SortDirection Direction);

public static class ServerSideSortBehavior
{
    public static readonly DependencyProperty SortCommandProperty = DependencyProperty.RegisterAttached(
        "SortCommand",
        typeof(ICommand),
        typeof(ServerSideSortBehavior),
        new PropertyMetadata(null, OnSortCommandChanged));

    public static ICommand? GetSortCommand(DependencyObject obj) =>
        (ICommand?)obj.GetValue(SortCommandProperty);

    public static void SetSortCommand(DependencyObject obj, ICommand? value) =>
        obj.SetValue(SortCommandProperty, value);

    private static void OnSortCommandChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGrid grid)
            return;

        grid.Sorting -= OnGridSorting;
        if (e.NewValue is ICommand)
            grid.Sorting += OnGridSorting;
    }

    private static void OnGridSorting(object sender, DataGridSortingEventArgs e)
    {
        if (sender is not DataGrid grid)
            return;

        var command = GetSortCommand(grid);
        if (command is null || string.IsNullOrWhiteSpace(e.Column.SortMemberPath))
            return;

        e.Handled = true;

        var nextDirection = e.Column.SortDirection == ListSortDirection.Ascending
            ? ListSortDirection.Descending
            : ListSortDirection.Ascending;

        foreach (var col in grid.Columns)
            col.SortDirection = null;

        e.Column.SortDirection = nextDirection;

        var args = new SortRequestArgs(
            e.Column.SortMemberPath,
            nextDirection == ListSortDirection.Ascending
                ? SortDirection.Ascending
                : SortDirection.Descending);

        if (command.CanExecute(args))
            command.Execute(args);
    }
}
