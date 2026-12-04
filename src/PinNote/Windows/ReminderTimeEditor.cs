using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace PinNote.Windows;

internal sealed class ReminderTimeEditor : StackPanel
{
    private const double RowHeight = 36;
    private readonly UniformGrid _timeParts;
    private readonly DatePicker _date;
    private readonly TextBox _hour;
    private readonly TextBox _minute;
    private readonly TextBox _second;
    private DateTimeKind _kind;
    private DateTime? _lastValue;
    private bool _settingValue;

    internal ReminderTimeEditor(DateTime initial)
    {
        HorizontalAlignment = HorizontalAlignment.Stretch;

        _date = new DatePicker
        {
            SelectedDateFormat = DatePickerFormat.Short,
            VerticalContentAlignment = VerticalAlignment.Center,
            Height = 36,
            ToolTip = "选择或输入提醒日期"
        };
        AutomationProperties.SetName(_date, "提醒日期");
        _date.SetResourceReference(StyleProperty, "ReminderDatePickerStyle");
        Children.Add(_date);

        _timeParts = new UniformGrid { Columns = 3 };
        var clock = new Border
        {
            CornerRadius = new CornerRadius(12),
            Margin = new Thickness(0, 6, 0, 0),
            Padding = new Thickness(2, 6, 2, 2),
            Child = _timeParts
        };
        clock.SetResourceReference(Border.BackgroundProperty, "MutedSurfaceBrush");
        Children.Add(clock);
        _hour = AddPart("时", "小时", 23, TimeSpan.FromHours(1));
        _minute = AddPart("分", "分钟", 59, TimeSpan.FromMinutes(1));
        _second = AddPart("秒", "秒钟", 59, TimeSpan.FromSeconds(1));
        _date.SelectedDateChanged += (_, _) => OnPartsChanged();
        _date.DateValidationError += (_, _) =>
        {
            // Clear the selection so WPF cannot silently restore the previous date on commit.
            _date.SelectedDate = null;
            SetFieldValidity(_date, false);
        };
        SetValue(initial);
    }

    internal event EventHandler? ValueChanged;

    internal void SetValue(DateTime value)
    {
        _settingValue = true;
        try
        {
            _kind = value.Kind;
            _date.SelectedDate = value.Date;
            // Assigning the same selected date does not replace text being edited.
            _date.Text = value.ToString("d", GetDateFormat());
            _hour.Text = FormatPart(value.Hour);
            _minute.Text = FormatPart(value.Minute);
            _second.Text = FormatPart(value.Second);
        }
        finally
        {
            _settingValue = false;
        }

        OnPartsChanged();
    }

    internal bool TryGetValue(out DateTime value)
    {
        var date = ReadDate();
        var hourValid = TryReadPart(_hour, 23, out var hour);
        var minuteValid = TryReadPart(_minute, 59, out var minute);
        var secondValid = TryReadPart(_second, 59, out var second);
        SetFieldValidity(_date, date.HasValue);

        if (date is { } day && hourValid && minuteValid && secondValid)
        {
            value = new DateTime(day.Year, day.Month, day.Day, hour, minute, second, _kind);
            return true;
        }

        value = default;
        return false;
    }

    internal bool Add(TimeSpan offset)
    {
        if (!TryGetValue(out var current))
        {
            return false;
        }

        DateTime updated;
        try
        {
            updated = current.Add(offset);
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }

        SetValue(updated);
        return true;
    }

    private DateTimeFormatInfo GetDateFormat()
    {
        var culture = DependencyPropertyHelper.GetValueSource(_date, LanguageProperty).BaseValueSource == BaseValueSource.Default
            ? CultureInfo.CurrentCulture
            : _date.Language.GetSpecificCulture();
        if (culture.Calendar is GregorianCalendar)
        {
            return culture.DateTimeFormat;
        }

        // WPF DatePicker uses the culture's Gregorian format, even if its default calendar differs.
        var calendar = culture.OptionalCalendars.OfType<GregorianCalendar>()
            .OrderBy(item => item.CalendarType != GregorianCalendarTypes.Localized)
            .FirstOrDefault();
        if (calendar is null)
        {
            return DateTimeFormatInfo.InvariantInfo;
        }

        var format = ((CultureInfo)culture.Clone()).DateTimeFormat;
        format.Calendar = calendar;
        return format;
    }

    private DateTime? ReadDate()
    {
        var format = GetDateFormat();
        if (_date.SelectedDate is { } selected && _date.Text == selected.ToString("d", format))
        {
            return selected;
        }

        return DateTime.TryParse(_date.Text, format, DateTimeStyles.None, out var typed) ? typed.Date : null;
    }

    private TextBox AddPart(string unit, string name, int maximum, TimeSpan step)
    {
        var field = new StackPanel { MaxWidth = 110 };
        var label = new TextBlock { Text = unit, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center };
        label.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        field.Children.Add(label);
        _timeParts.Children.Add(field);
        var part = new Grid { Height = RowHeight };
        part.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        part.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(38) });
        part.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        field.Children.Add(part);

        var input = new TextBox
        {
            Padding = new Thickness(1, 0, 1, 0),
            MinWidth = 0,
            FontSize = 22,
            FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = $"{name}（00–{maximum}），↑ 增加，↓ 减少"
        };
        AutomationProperties.SetName(input, name);
        input.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
        input.Background = Brushes.Transparent;
        input.GotKeyboardFocus += (_, _) => input.SelectAll();
        input.LostKeyboardFocus += (_, _) =>
        {
            if (TryReadPart(input, maximum, out var number))
            {
                input.Text = FormatPart(number);
            }
        };
        input.PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers == ModifierKeys.None && e.Key is Key.Up or Key.Down)
            {
                if (Add(e.Key == Key.Up ? step : -step))
                {
                    input.SelectAll();
                }

                e.Handled = true;
            }
        };
        input.TextChanged += (_, _) => OnPartsChanged();
        Grid.SetColumn(input, 1);
        var increase = CreateStepButton("+", $"增加一{name}", step);
        Grid.SetColumn(increase, 2);
        part.Children.Add(CreateStepButton("−", $"减少一{name}", -step));
        part.Children.Add(input);
        part.Children.Add(increase);
        return input;
    }

    private Button CreateStepButton(string symbol, string label, TimeSpan step)
    {
        var button = new Button
        {
            MaxWidth = 28,
            Height = RowHeight - 6,
            Focusable = false,
            Content = symbol,
            ToolTip = label
        };
        button.SetResourceReference(StyleProperty, "ReminderStepButtonStyle");
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => Add(step);
        return button;
    }

    private void OnPartsChanged()
    {
        if (_settingValue)
        {
            return;
        }

        var previous = _lastValue;
        _lastValue = TryGetValue(out var value) ? value : null;
        if (_lastValue.HasValue && (previous is not { } oldValue || oldValue != value || oldValue.Kind != value.Kind))
        {
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private static bool TryReadPart(TextBox input, int maximum, out int value)
    {
        var text = input.Text.AsSpan().Trim();
        var valid = int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value)
            && text.Length <= 2 && value <= maximum;
        SetFieldValidity(input, valid);
        return valid;
    }

    private static string FormatPart(int value) => value.ToString("00", CultureInfo.InvariantCulture);

    private static void SetFieldValidity(Control field, bool valid)
    {
        if (!valid)
            field.SetResourceReference(Control.BorderBrushProperty, "DangerBrush");
        else if (field is DatePicker)
            field.SetResourceReference(Control.BorderBrushProperty, "DividerBrush");
        else
            field.BorderBrush = Brushes.Transparent;
    }
}
