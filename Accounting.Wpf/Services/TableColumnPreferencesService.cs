using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Accounting.Wpf.Services;

public sealed record TableColumnMetadata(string Header, bool IsRecommendedSummary = true);

public sealed record TableDefinition(
    string TableKey,
    string DisplayName,
    string SectionName,
    IReadOnlyList<TableColumnMetadata> Columns);

public interface ITableColumnPreferencesService
{
    IReadOnlyList<TableDefinition> Tables { get; }
    event EventHandler? PreferencesChanged;

    TableDefinition? GetTableDefinition(string tableKey);
    bool IsColumnVisible(string tableKey, string columnHeader);
    int GetVisibleColumnCount(string tableKey);
    void SetColumnVisible(string tableKey, string columnHeader, bool isVisible, bool save = true);
    void SetTableVisibleColumns(string tableKey, IEnumerable<string> visibleHeaders, bool save = true);
    void ApplyRecommendedSummaryPreset(string tableKey, bool save = true);
    void ShowAllColumns(string tableKey, bool save = true);
    void Save();
}

public sealed class TableColumnPreferencesService : ITableColumnPreferencesService
{
    private readonly string _settingsFilePath;
    private readonly Dictionary<string, HashSet<string>> _hiddenColumnsByTable = new(StringComparer.Ordinal);
    private readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };

    public static ITableColumnPreferencesService? Current { get; private set; }

    public TableColumnPreferencesService(string settingsFilePath)
    {
        _settingsFilePath = settingsFilePath;
        Tables = BuildTableDefinitions();
        Load();
        Current = this;
    }

    public IReadOnlyList<TableDefinition> Tables { get; }

    public event EventHandler? PreferencesChanged;

    public TableDefinition? GetTableDefinition(string tableKey) =>
        Tables.FirstOrDefault(t => string.Equals(t.TableKey, tableKey, StringComparison.Ordinal));

    public bool IsColumnVisible(string tableKey, string columnHeader)
    {
        if (string.IsNullOrWhiteSpace(tableKey) || string.IsNullOrWhiteSpace(columnHeader))
            return true;

        return !_hiddenColumnsByTable.TryGetValue(tableKey, out var hidden) || !hidden.Contains(columnHeader);
    }

    public int GetVisibleColumnCount(string tableKey)
    {
        var def = GetTableDefinition(tableKey);
        if (def is null) return 0;
        if (!_hiddenColumnsByTable.TryGetValue(tableKey, out var hidden))
            return def.Columns.Count;
        return def.Columns.Count(c => !hidden.Contains(c.Header));
    }

    public void SetColumnVisible(string tableKey, string columnHeader, bool isVisible, bool save = true)
    {
        var def = GetTableDefinition(tableKey);
        if (def is null) return;

        if (!_hiddenColumnsByTable.TryGetValue(tableKey, out var hidden))
        {
            hidden = new HashSet<string>(StringComparer.Ordinal);
            _hiddenColumnsByTable[tableKey] = hidden;
        }

        if (isVisible)
        {
            hidden.Remove(columnHeader);
        }
        else
        {
            var remainingVisible = def.Columns.Count(c => !hidden.Contains(c.Header) && !string.Equals(c.Header, columnHeader, StringComparison.Ordinal));
            if (remainingVisible == 0)
                return;
            hidden.Add(columnHeader);
        }

        if (save)
            Save();
        else
            PreferencesChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetTableVisibleColumns(string tableKey, IEnumerable<string> visibleHeaders, bool save = true)
    {
        var def = GetTableDefinition(tableKey);
        if (def is null) return;

        var visibleSet = new HashSet<string>(visibleHeaders, StringComparer.Ordinal);
        if (visibleSet.Count == 0 && def.Columns.Count > 0)
            visibleSet.Add(def.Columns[0].Header);

        var hidden = def.Columns
            .Where(c => !visibleSet.Contains(c.Header))
            .Select(c => c.Header)
            .ToHashSet(StringComparer.Ordinal);

        _hiddenColumnsByTable[tableKey] = hidden;

        if (save)
            Save();
        else
            PreferencesChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ApplyRecommendedSummaryPreset(string tableKey, bool save = true)
    {
        var def = GetTableDefinition(tableKey);
        if (def is null) return;

        var visible = def.Columns.Where(c => c.IsRecommendedSummary).Select(c => c.Header);
        SetTableVisibleColumns(tableKey, visible, save);
    }

    public void ShowAllColumns(string tableKey, bool save = true)
    {
        _hiddenColumnsByTable[tableKey] = new HashSet<string>(StringComparer.Ordinal);
        if (save)
            Save();
        else
            PreferencesChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Save()
    {
        var dir = Path.GetDirectoryName(_settingsFilePath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        var dto = _hiddenColumnsByTable
            .Where(kv => kv.Value.Count > 0)
            .ToDictionary(kv => kv.Key, kv => kv.Value.OrderBy(x => x).ToList());

        var json = JsonSerializer.Serialize(dto, _jsonOptions);
        File.WriteAllText(_settingsFilePath, json);
        PreferencesChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Load()
    {
        _hiddenColumnsByTable.Clear();
        if (!File.Exists(_settingsFilePath))
            return;

        try
        {
            var json = File.ReadAllText(_settingsFilePath);
            var dto = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(json);
            if (dto is null) return;

            foreach (var (tableKey, hiddenList) in dto)
            {
                var def = GetTableDefinition(tableKey);
                if (def is null || hiddenList is null) continue;

                var validHidden = hiddenList
                    .Where(h => def.Columns.Any(c => c.Header == h))
                    .ToHashSet(StringComparer.Ordinal);

                // Ensure at least 1 column always remains visible
                if (validHidden.Count >= def.Columns.Count && def.Columns.Count > 0)
                    validHidden.Remove(def.Columns[0].Header);

                _hiddenColumnsByTable[tableKey] = validHidden;
            }
        }
        catch
        {
            // Ignore corrupted preferences file and fall back to all visible
            _hiddenColumnsByTable.Clear();
        }
    }

    private static IReadOnlyList<TableDefinition> BuildTableDefinitions() => new[]
    {
        new TableDefinition(
            "MembersGrid",
            "اعضا و طرف‌حساب‌ها",
            "اعضا و طرف‌حساب‌ها",
            new TableColumnMetadata[]
            {
                new("کد عضویت", true),
                new("نام عضو / عنوان قانونی", true),
                new("نام پدر", false),
                new("نام تجاری (حقوقی)", false),
                new("شماره ثبت", false),
                new("نوع", false),
                new("کد / شناسه ملی", true),
                new("شماره تماس", true),
                new("ایمیل", false),
                new("شماره کارت / شبا", false),
                new("آدرس", false),
                new("وام فعال", true),
                new("مانده پس‌انداز (ریال)", true),
                new("مانده وام جاری (ریال)", true),
                new("تاریخ عضویت", true),
                new("تاریخ ثبت", false),
                new("وضعیت", true),
                new("عملیات", true)
            }),

        new TableDefinition(
            "LoansGrid",
            "وام‌ها، اقساط و تعهدات",
            "وام‌ها و اقساط",
            new TableColumnMetadata[]
            {
                new("کد پرونده / قسط", true),
                new("شماره وام", false),
                new("نوع وظیفه", false),
                new("وام‌گیرنده / عضو", true),
                new("کد / شناسه ملی", false),
                new("عنوان وام / قسط / وظیفه", true),
                new("پرونده والد", false),
                new("شماره قسط", false),
                new("نوع حق عضویت", false),
                new("دوره حق عضویت", false),
                new("سررسید", true),
                new("تاریخ تکمیل", false),
                new("پیشرفت اقساط", true),
                new("اصل وام (ریال)", false),
                new("کارمزد (%)", false),
                new("ضامن", false),
                new("منبع ایجاد", false),
                new("مبلغ تعهد (ریال)", true),
                new("وصول‌شده (ریال)", true),
                new("باقی‌مانده (ریال)", true),
                new("وضعیت", true),
                new("یادداشت / توضیحات", false),
                new("عملیات", true)
            }),

        new TableDefinition(
            "MembershipFeesGrid",
            "حق عضویت اعضا",
            "حق عضویت اعضا",
            new TableColumnMetadata[]
            {
                new("کد سند", true),
                new("نام عضو", true),
                new("کد / شناسه ملی", false),
                new("عنوان حق عضویت", true),
                new("نوع حق عضویت", true),
                new("سال دوره", false),
                new("ماه دوره", false),
                new("عنوان دوره", true),
                new("سررسید", true),
                new("تاریخ پرداخت", false),
                new("مبلغ حق عضویت (ریال)", true),
                new("وصول‌شده (ریال)", true),
                new("باقی‌مانده (ریال)", true),
                new("وضعیت", true),
                new("یادداشت", false),
                new("عملیات", true)
            }),

        new TableDefinition(
            "JournalEntriesGrid",
            "دفتر اسناد و تراکنش‌های واقعی",
            "اسناد مالی و دفتر کل",
            new TableColumnMetadata[]
            {
                new("شماره سند", true),
                new("تاریخ ثبت", true),
                new("نوع عملیات", true),
                new("طرف مبدأ", true),
                new("طرف مقصد", true),
                new("حساب مبدأ", false),
                new("حساب مقصد", false),
                new("روش پرداخت", false),
                new("کد پیگیری", false),
                new("بدهکار / خروجی", true),
                new("بستانکار / ورودی", true),
                new("تخصیص‌نیافته", true),
                new("وضعیت", true),
                new("شرح سند", true),
                new("وضعیت برگشت", false),
                new("عملیات", true)
            }),

        new TableDefinition(
            "VirtualLedgerGrid",
            "دفتر کل حساب‌های مجازی",
            "اسناد مالی و دفتر کل",
            new TableColumnMetadata[]
            {
                new("کد ردیف", true),
                new("تاریخ", true),
                new("نوع حرکت", true),
                new("حساب مبدأ (بدهکار)", true),
                new("حساب مقصد (بستانکار)", true),
                new("مبلغ (ریال)", true),
                new("وظیفه / قسط مرتبط", false),
                new("وضعیت", true),
                new("شرح", true),
                new("ارتباط با سند واقعی", false),
                new("وضعیت برگشت", false),
                new("عملیات", true)
            }),

        new TableDefinition(
            "RealAccountsGrid",
            "حساب‌های واقعی (بانکی / نقدی)",
            "حساب‌های واقعی و مجازی",
            new TableColumnMetadata[]
            {
                new("عنوان حساب", true),
                new("نام بانک / محل نگهداری", true),
                new("شماره حساب / کارت / شبا", true),
                new("موجودی فعلی (ریال)", true),
                new("تاریخ ایجاد", false),
                new("وضعیت", true),
                new("عملیات", true)
            }),

        new TableDefinition(
            "VirtualAccountsGrid",
            "حساب‌های مجازی و سرفصل‌ها",
            "حساب‌های واقعی و مجازی",
            new TableColumnMetadata[]
            {
                new("عنوان حساب مجازی / سرفصل", true),
                new("نوع حساب", true),
                new("مالک / طرف حساب", true),
                new("مانده (ریال)", true),
                new("تاریخ ایجاد", false),
                new("وضعیت", true),
                new("عملیات", true)
            }),

        new TableDefinition(
            "TrialBalanceGrid",
            "گزارش تراز آزمایشی",
            "گزارش‌ها و تنظیمات",
            new TableColumnMetadata[]
            {
                new("کد حساب", true),
                new("عنوان سرفصل / حساب", true),
                new("گروه حساب", true),
                new("مالک", false),
                new("گردش بدهکار (ریال)", true),
                new("گردش بستانکار (ریال)", true),
                new("مانده فعلی (ریال)", true),
                new("وضعیت", true)
            }),

        new TableDefinition(
            "UrgentInstallmentsGrid",
            "اقساط معوق و نزدیک سررسید",
            "داشبورد",
            new TableColumnMetadata[]
            {
                new("کد قسط", true),
                new("وام‌گیرنده", true),
                new("وام والد", false),
                new("شرح قسط", true),
                new("سررسید", true),
                new("مانده (ریال)", true),
                new("وضعیت", true)
            }),

        new TableDefinition(
            "RecentTransactionsGrid",
            "آخرین تراکنش‌ها و اسناد ثبت‌شده",
            "داشبورد",
            new TableColumnMetadata[]
            {
                new("شماره سند", true),
                new("تاریخ ثبت", true),
                new("نوع عملیات", true),
                new("مبدأ", true),
                new("مقصد", true),
                new("حساب واقعی", false),
                new("روش پرداخت", false),
                new("کد پیگیری", false),
                new("مبلغ (ریال)", true),
                new("وضعیت", true),
                new("شرح", false)
            }),

        new TableDefinition(
            "SmsLogsGrid",
            "تاریخچه و وضعیت پیامک‌ها",
            "پنل پیامک",
            new TableColumnMetadata[]
            {
                new("تاریخ ثبت", true),
                new("گیرنده", true),
                new("شماره موبایل", true),
                new("نوع رویداد", true),
                new("متن پیامک", true),
                new("وضعیت ارسال", true),
                new("کد پیگیری کاوه‌نگار", false),
                new("توضیح وضعیت", false),
                new("خط ارسال", false),
                new("هزینه (ریال)", false),
                new("عملیات", true)
            })
    };
}
