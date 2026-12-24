using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using MelodayMusic.Services;

namespace MelodayMusic.Controls;

/// <summary>
/// A time of day in the shared field style: one rounded field showing "10:00 AM" with a clock at the end, which opens
/// the system time picker. It replaces TimePicker, whose separate hour, minute and AM/PM boxes didn't match the fields beside it.
/// </summary>
public sealed partial class TimeField : UserControl
{
    private readonly TextBlock _header;
    private readonly TextBlock _value;
    private readonly Button _field;
    private TimeSpan _time;

    public TimeField()
    {
        var resources = Application.Current.Resources;
        _header = new TextBlock
        {
            FontFamily = (FontFamily)resources["MelodayFont"],
            FontSize = (double)resources["MelodayFontBody"],
            Foreground = (Brush)(resources.TryGetValue("TextControlHeaderForeground", out var header) ? header : resources["MelodayTextPrimaryBrush"]),
            Margin = new Thickness(0, 0, 0, UiScale.Size(8)),
            Visibility = Visibility.Collapsed,
        };
        _value = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var clock = new LucideIcon
        {
            Icon = "Clock",
            Width = (double)resources["MelodayIconS"],
            Height = (double)resources["MelodayIconS"],
            Foreground = (Brush)resources["MelodayTextSecondaryBrush"],
            VerticalAlignment = VerticalAlignment.Center,
        };
        var layout = new Grid { ColumnSpacing = UiScale.Size(8) };
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(clock, 1);
        layout.Children.Add(_value);
        layout.Children.Add(clock);
        _field = new Button { Style = (Style)resources["MelodayFieldButtonStyle"], Content = layout };
        _field.Click += (_, _) => Open();
        Content = new StackPanel { Children = { _header, _field } };
        HorizontalAlignment = HorizontalAlignment.Stretch;
        Refresh();
    }

    public event EventHandler? TimeChanged;

    public string Header
    {
        get => _header.Text;
        set
        {
            _header.Text = value;
            _header.Visibility = string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;
            Refresh();
        }
    }

    public TimeSpan Time
    {
        get => _time;
        set
        {
            var time = TimeSpan.FromMinutes(Math.Floor(((value.TotalMinutes % 1440) + 1440) % 1440));
            if (time == _time) return;
            _time = time;
            Refresh();
            TimeChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public int MinuteIncrement { get; set; } = 1;

    public string ClockIdentifier { get; set; } = "12HourClock";

    private void Open()
    {
        var flyout = new TimePickerFlyout { ClockIdentifier = ClockIdentifier, MinuteIncrement = MinuteIncrement, Time = _time };
        flyout.TimePicked += (_, e) => Time = e.NewTime;
        flyout.ShowAt(_field);
    }

    private void Refresh()
    {
        var text = DateTime.Today.Add(_time).ToString(ClockIdentifier == "24HourClock" ? "HH:mm" : "h:mm tt", CultureInfo.InvariantCulture);
        _value.Text = text;
        AutomationProperties.SetName(_field, string.IsNullOrEmpty(_header.Text) ? text : $"{_header.Text}, {text}");
    }
}
