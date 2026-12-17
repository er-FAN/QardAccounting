using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Accounting.Wpf.Helpers;

namespace Accounting.Wpf.Controls;

public partial class PersianDatePicker : UserControl
{
    public static readonly DependencyProperty SelectedPersianDateProperty =
        DependencyProperty.Register(
            nameof(SelectedPersianDate),
            typeof(string),
            typeof(PersianDatePicker),
            new FrameworkPropertyMetadata(
                string.Empty,
                FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public static readonly DependencyProperty PlaceholderProperty =
        DependencyProperty.Register(
            nameof(Placeholder),
            typeof(string),
            typeof(PersianDatePicker),
            new PropertyMetadata("1405/09/26"));

    public static readonly DependencyProperty ShowTimeProperty =
        DependencyProperty.Register(
            nameof(ShowTime),
            typeof(bool),
            typeof(PersianDatePicker),
            new PropertyMetadata(false));

    private int _viewYear;
    private int _viewMonth;
    private int _selectedHour;
    private int _selectedMinute;
    private bool _suppressSelectionEvents;

    public PersianDatePicker()
    {
        InitializeComponent();
        InitializePickers();
    }

    public string SelectedPersianDate
    {
        get => (string)GetValue(SelectedPersianDateProperty);
        set => SetValue(SelectedPersianDateProperty, value);
    }

    public string Placeholder
    {
        get => (string)GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value);
    }

    public bool ShowTime
    {
        get => (bool)GetValue(ShowTimeProperty);
        set => SetValue(ShowTimeProperty, value);
    }

    private void InitializePickers()
    {
        _suppressSelectionEvents = true;
        try
        {
            foreach (var name in PersianDateHelper.MonthNames)
                MonthComboBox.Items.Add(name);

            var (currentYear, currentMonth, _) = PersianDateHelper.GetPersianYmd(DateTime.Now);
            for (var y = currentYear - 80; y <= currentYear + 25; y++)
                YearComboBox.Items.Add(y);

            for (var h = 0; h < 24; h++)
                HourComboBox.Items.Add($"{h:00}");

            for (var m = 0; m < 60; m += 5)
                MinuteComboBox.Items.Add($"{m:00}");

            _viewYear = currentYear;
            _viewMonth = currentMonth;
            _selectedHour = DateTime.Now.Hour;
            _selectedMinute = (DateTime.Now.Minute / 5) * 5;
        }
        finally
        {
            _suppressSelectionEvents = false;
        }
    }

    private void ToggleCalendarButton_Click(object sender, RoutedEventArgs e)
    {
        CalendarPopup.IsOpen = !CalendarPopup.IsOpen;
    }

    private void CalendarPopup_Opened(object? sender, EventArgs e)
    {
        var (todayY, todayM, _) = PersianDateHelper.GetPersianYmd(DateTime.Now);
        if (PersianDateHelper.TryParsePersianParts(SelectedPersianDate, out var y, out var m, out _, out var h, out var min))
        {
            _viewYear = y;
            _viewMonth = m;
            _selectedHour = h;
            _selectedMinute = min;
        }
        else
        {
            _viewYear = todayY;
            _viewMonth = todayM;
            _selectedHour = DateTime.Now.Hour;
            _selectedMinute = (DateTime.Now.Minute / 5) * 5;
        }

        SyncSelectors();
        RebuildCalendarGrid();
    }

    private void SyncSelectors()
    {
        _suppressSelectionEvents = true;
        try
        {
            if (_viewMonth >= 1 && _viewMonth <= 12)
                MonthComboBox.SelectedIndex = _viewMonth - 1;

            if (!YearComboBox.Items.Contains(_viewYear))
                YearComboBox.Items.Add(_viewYear);
            YearComboBox.SelectedItem = _viewYear;

            HourComboBox.SelectedItem = $"{_selectedHour:00}";
            var roundedMin = (_selectedMinute / 5) * 5;
            MinuteComboBox.SelectedItem = $"{roundedMin:00}";
        }
        finally
        {
            _suppressSelectionEvents = false;
        }
    }

    private void MonthOrYearChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelectionEvents) return;
        if (MonthComboBox.SelectedIndex >= 0)
            _viewMonth = MonthComboBox.SelectedIndex + 1;
        if (YearComboBox.SelectedItem is int y)
            _viewYear = y;

        RebuildCalendarGrid();
    }

    private void TimeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelectionEvents) return;
        if (HourComboBox.SelectedItem is string hs && int.TryParse(hs, out var h))
            _selectedHour = h;
        if (MinuteComboBox.SelectedItem is string ms && int.TryParse(ms, out var min))
            _selectedMinute = min;

        if (ShowTime && PersianDateHelper.TryParsePersianParts(SelectedPersianDate, out var y, out var m, out var d, out _, out _))
        {
            SelectedPersianDate = PersianDateHelper.FormatPersianDate(y, m, d, includeTime: true, _selectedHour, _selectedMinute);
        }
    }

    private void PrevMonthButton_Click(object sender, RoutedEventArgs e)
    {
        _viewMonth--;
        if (_viewMonth < 1)
        {
            _viewMonth = 12;
            _viewYear--;
        }
        SyncSelectors();
        RebuildCalendarGrid();
    }

    private void NextMonthButton_Click(object sender, RoutedEventArgs e)
    {
        _viewMonth++;
        if (_viewMonth > 12)
        {
            _viewMonth = 1;
            _viewYear++;
        }
        SyncSelectors();
        RebuildCalendarGrid();
    }

    private void TodayButton_Click(object sender, RoutedEventArgs e)
    {
        var now = DateTime.Now;
        var (y, m, d) = PersianDateHelper.GetPersianYmd(now);
        _viewYear = y;
        _viewMonth = m;
        _selectedHour = now.Hour;
        _selectedMinute = now.Minute;
        SelectedPersianDate = PersianDateHelper.FormatPersianDate(y, m, d, ShowTime, _selectedHour, _selectedMinute);
        if (!ShowTime)
            CalendarPopup.IsOpen = false;
        else
        {
            SyncSelectors();
            RebuildCalendarGrid();
        }
    }

    private void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        SelectedPersianDate = string.Empty;
        CalendarPopup.IsOpen = false;
    }

    private void RebuildCalendarGrid()
    {
        DaysGrid.Children.Clear();
        if (_viewYear < 1300 || _viewYear > 1599 || _viewMonth < 1 || _viewMonth > 12)
            return;

        var offset = PersianDateHelper.GetFirstDayOfMonthOffset(_viewYear, _viewMonth);
        var daysInMonth = PersianDateHelper.GetDaysInPersianMonth(_viewYear, _viewMonth);

        var (todayY, todayM, todayD) = PersianDateHelper.GetPersianYmd(DateTime.Now);
        var hasSelected = PersianDateHelper.TryParsePersianParts(SelectedPersianDate, out var selY, out var selM, out var selD, out _, out _);

        var primaryBrush = TryFindResource("BrandPrimaryBrush") as Brush ?? Brushes.Teal;
        var softBrush = TryFindResource("BrandSoftSurfaceBrush") as Brush ?? Brushes.LightCyan;
        var textBrush = TryFindResource("TextPrimaryBrush") as Brush ?? Brushes.Black;
        var dangerBrush = TryFindResource("DangerTextBrush") as Brush ?? Brushes.Crimson;

        for (var i = 0; i < offset; i++)
        {
            DaysGrid.Children.Add(new Border { Background = Brushes.Transparent });
        }

        for (var day = 1; day <= daysInMonth; day++)
        {
            var currentDay = day;
            var isToday = _viewYear == todayY && _viewMonth == todayM && day == todayD;
            var isSelected = hasSelected && _viewYear == selY && _viewMonth == selM && day == selD;
            var dayCol = (offset + day - 1) % 7;
            var isFriday = dayCol == 6;

            var btn = new Button
            {
                Content = day.ToString(),
                Height = 32,
                Margin = new Thickness(2),
                Padding = new Thickness(0),
                FontSize = 12,
                FontWeight = isSelected || isToday ? FontWeights.Bold : FontWeights.Normal,
                Cursor = System.Windows.Input.Cursors.Hand,
                Background = isSelected ? primaryBrush : (isToday ? softBrush : Brushes.Transparent),
                Foreground = isSelected ? Brushes.White : (isFriday ? dangerBrush : textBrush),
                BorderBrush = isToday && !isSelected ? primaryBrush : Brushes.Transparent,
                BorderThickness = new Thickness(isToday && !isSelected ? 1 : 0)
            };

            var template = new ControlTemplate(typeof(Button));
            var borderFactory = new FrameworkElementFactory(typeof(Border));
            borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
            borderFactory.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            borderFactory.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            borderFactory.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });

            var cpFactory = new FrameworkElementFactory(typeof(ContentPresenter));
            cpFactory.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cpFactory.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            borderFactory.AppendChild(cpFactory);
            template.VisualTree = borderFactory;

            if (!isSelected)
            {
                var hoverTrigger = new Trigger { Property = IsMouseOverProperty, Value = true };
                hoverTrigger.Setters.Add(new Setter(BackgroundProperty, softBrush));
                template.Triggers.Add(hoverTrigger);
            }

            btn.Template = template;
            btn.Click += (_, _) =>
            {
                SelectedPersianDate = PersianDateHelper.FormatPersianDate(_viewYear, _viewMonth, currentDay, ShowTime, _selectedHour, _selectedMinute);
                if (!ShowTime)
                    CalendarPopup.IsOpen = false;
                else
                    RebuildCalendarGrid();
            };

            DaysGrid.Children.Add(btn);
        }

        var remaining = 42 - (offset + daysInMonth);
        for (var i = 0; i < remaining; i++)
        {
            DaysGrid.Children.Add(new Border { Background = Brushes.Transparent });
        }
    }
}
