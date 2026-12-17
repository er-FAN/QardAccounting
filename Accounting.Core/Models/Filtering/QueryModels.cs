using System;
using System.Collections.Generic;

namespace Accounting.Core.Models.Filtering;

/// <summary>
/// Data type of a filterable column, determining which operators and input controls are valid.
/// </summary>
public enum FilterDataType
{
    Text = 1,
    Numeric = 2,
    Date = 3,
    Selection = 4,
    Boolean = 5
}

/// <summary>
/// Comparison operator applied to a column filter.
/// </summary>
public enum FilterOperator
{
    // Text
    Contains = 1,
    Equals = 2,
    StartsWith = 3,
    EndsWith = 4,
    IsEmpty = 5,
    IsNotEmpty = 6,

    // Numeric & Date
    GreaterThanOrEqual = 10,
    LessThanOrEqual = 11,
    Between = 12,

    // Selection / Multi-value
    In = 20
}

public enum SortDirection
{
    Ascending = 1,
    Descending = 2
}

/// <summary>
/// Represents a single typed filter criterion on a column. Multiple filters in a <see cref="QueryRequest"/>
/// are combined using logical AND.
/// </summary>
public sealed class ColumnFilter
{
    public string FieldName { get; set; } = string.Empty;
    public string DisplayLabel { get; set; } = string.Empty;
    public FilterDataType DataType { get; set; }
    public FilterOperator Operator { get; set; }

    public string? TextValue { get; set; }
    public decimal? NumericFrom { get; set; }
    public decimal? NumericTo { get; set; }
    public DateTime? DateFromUtc { get; set; }
    public DateTime? DateToUtc { get; set; }
    public bool? BoolValue { get; set; }
    public List<string> SelectedValues { get; set; } = new();

    /// <summary>
    /// Human-readable Persian summary shown inside active filter chips.
    /// </summary>
    public string DisplaySummary { get; set; } = string.Empty;
}

public sealed class SortDescriptor
{
    public string FieldName { get; set; } = string.Empty;
    public SortDirection Direction { get; set; } = SortDirection.Descending;
}

/// <summary>
/// Standard server-side query request carrying pagination, sorting, quick search, and typed multi-column filters.
/// </summary>
public sealed class QueryRequest
{
    public int PageNumber { get; set; } = 1;
    public int PageSize { get; set; } = 25;
    public string? QuickSearch { get; set; }
    public SortDescriptor? Sort { get; set; }
    public List<ColumnFilter> Filters { get; set; } = new();
}

/// <summary>
/// Standard server-side paged response with total count and full-result financial aggregates.
/// </summary>
public sealed class PagedResult<T>
{
    public IReadOnlyList<T> Items { get; init; } = Array.Empty<T>();
    public int TotalCount { get; init; }
    public int PageNumber { get; init; }
    public int PageSize { get; init; }
    public int TotalPages => PageSize <= 0 ? 1 : Math.Max(1, (int)Math.Ceiling(TotalCount / (double)PageSize));
    public IReadOnlyDictionary<string, decimal> Aggregates { get; init; } = new Dictionary<string, decimal>();
}
