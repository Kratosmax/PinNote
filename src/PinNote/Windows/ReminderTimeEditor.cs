using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace PinNote.Windows;

internal sealed class ReminderTimeEditor : StackPanel
{
    private const double RowHeight = 40;
    private const double PartWidth = 46;
    private const double StepButtonWidth = 20;
    private readonly DatePicker _date;
    private readonly TextBox _hour;
    private readonly TextBox _minute;
    private readonly TextBox _second;
    private DateTimeKind _kind;
    private DateTime? _lastValue;
    private bool _settingValue;

    internal ReminderTimeEditor(DateTime initial)
    {
        var row = new Grid { Height = RowHeight };
        row.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 110, MaxWidth = 220 });
        Children.Add(row);

        _date = new DatePicker
        {
            SelectedDateFormat = DatePickerFormat.Short,
            VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = "选择或输入提醒日期"
        };
        AutomationProperties.SetName(_date, "提醒日期");
        _date.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
        _date.SetResourceReference(Control.BackgroundProperty, "SurfaceRaisedBrush");
        _date.SetResourceReference(DatePicker.CalendarStyleProperty, "LargeCalendarStyle");
        row.Children.Add(_date);

        _hour = AddPart(row, "小时", 23, TimeSpan.FromHours(1));
        _minute = AddPart(row, "分钟", 59, TimeSpan.FromMinutes(1));
        _second = AddPart(row, "秒钟", 59, TimeSpan.FromSeconds(1));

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

    private TextBox AddPart(Grid row, string name, int maximum, TimeSpan step)
    {
        var column = row.ColumnDefinitions.Count;
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PartWidth) });

        var part = new Grid { Margin = new Thickness(4, 0, 0, 0) };
        part.ColumnDefinitions.Add(new ColumnDefinition());
        part.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(StepButtonWidth) });
        Grid.SetColumn(part, column);
        row.Children.Add(part);

        var input = new TextBox
        {
            Padding = new Thickness(1, 0, 1, 0),
            TextAlignment = TextAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = $"{name}（00–{maximum}），↑ 增加，↓ 减少"
        };
        AutomationProperties.SetName(input, name);
        input.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
        input.SetResourceReference(Control.BackgroundProperty, "SurfaceRaisedBrush");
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
        part.Children.Add(input);

        var buttons = new StackPanel();
        Grid.SetColumn(buttons, 1);
        buttons.Children.Add(CreateStepButton("+", $"增加一{name}", step));
        buttons.Children.Add(CreateStepButton("−", $"减少一{name}", -step));
        part.Children.Add(buttons);
        return input;
    }

    private Button CreateStepButton(string symbol, string label, TimeSpan step)
    {
        var button = new Button
        {
            Width = StepButtonWidth,
            Height = RowHeight / 2,
            Padding = new Thickness(0),
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 12,
            Focusable = false,
            Content = symbol,
            ToolTip = label
        };
        button.SetResourceReference(StyleProperty, "IconButtonStyle");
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
        var valid = int.TryParse(input.Text, NumberStyles.None, CultureInfo.InvariantCulture, out value)
            && input.Text.Length <= 2 && value <= maximum;
        SetFieldValidity(input, valid);
        return valid;
    }

    private static string FormatPart(int value) => value.ToString("00", CultureInfo.InvariantCulture);

    private static void SetFieldValidity(Control field, bool valid) =>
        field.SetResourceReference(Control.BorderBrushProperty, valid ? "BorderBrush" : "DangerBrush");
}
