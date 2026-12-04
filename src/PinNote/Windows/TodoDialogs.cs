using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using PinNote.Core.Models;
using PinNote.Core.Reminders;
using PinNote.Infrastructure;

namespace PinNote.Windows;

internal readonly record struct TodoReminderSelection(DateTimeOffset? Due, ReminderLevel Level, long? CountdownDurationSeconds = null);

internal static class TodoDialogs
{
    public static string? PromptForTitle(Window owner, string title, string initial = "", string label = "待办事项")
    {
        var dialog = Create(owner, title, 520, 300);
        var panel = CreatePanel();
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(42) });
        panel.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold });
        var input = new TextBox
        {
            Text = initial,
            MinHeight = 110,
            Padding = new Thickness(10, 8, 10, 8),
            VerticalContentAlignment = VerticalAlignment.Top,
            TextWrapping = TextWrapping.Wrap,
            AcceptsReturn = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        Grid.SetRow(input, 1);
        panel.Children.Add(input);
        panel.Children.Add(ButtonRow(dialog, () => !string.IsNullOrWhiteSpace(input.Text), row: 2));
        SetContent(dialog, panel);
        dialog.Loaded += (_, _) => { input.Focus(); input.SelectAll(); };
        return dialog.ShowDialog() == true ? input.Text.Trim() : null;
    }
    public static TodoReminderSelection? PromptForReminder(
        Window owner,
        string title,
        DateTimeOffset? initial,
        ReminderLevel initialLevel,
        bool allowClear,
        TodoCreationKind kind = TodoCreationKind.Todo,
        AppSettings? settings = null,
        Action? onPresetsChanged = null) =>
        ShowReminderDialog(owner, title, initial, initialLevel, allowClear, kind, settings, onPresetsChanged);

    public static (string Title, DateTimeOffset Due, ReminderLevel Level, long? CountdownDurationSeconds)? PromptForNewReminder(
        Window owner,
        TodoCreationKind kind,
        AppSettings settings,
        string initialTitle = "",
        Action? onPresetsChanged = null)
    {
        var name = kind switch
        {
            TodoCreationKind.Countdown => "倒计时",
            TodoCreationKind.Alarm => "闹钟",
            _ => "待办"
        };
        var titleInput = new TextBox
        {
            Text = initialTitle,
            Height = 34,
            Padding = new Thickness(9, 0, 9, 0),
            VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 6, 0, 12)
        };
        var selection = ShowReminderDialog(owner, $"新建{name}", null, ReminderLevel.Normal,
            allowClear: false, kind: kind, settings: settings, onPresetsChanged: onPresetsChanged, titleInput: titleInput);
        return selection is { Due: { } due } reminder
            ? (string.IsNullOrWhiteSpace(titleInput.Text) ? name : titleInput.Text.Trim(), due, reminder.Level, reminder.CountdownDurationSeconds)
            : null;
    }

    private static TodoReminderSelection? ShowReminderDialog(
        Window owner,
        string title,
        DateTimeOffset? initial,
        ReminderLevel initialLevel,
        bool allowClear,
        TodoCreationKind kind,
        AppSettings? settings,
        Action? onPresetsChanged,
        TextBox? titleInput = null)
    {
        var anchor = ToWholeSecond(DateTimeOffset.Now);
        var now = anchor.LocalDateTime;
        var anchorReset = false;
        var value = initial?.LocalDateTime ?? (kind switch
        {
            TodoCreationKind.Countdown => now.AddMinutes(1),
            TodoCreationKind.Alarm => now,
            _ => now.AddHours(1)
        });
        var countdown = kind == TodoCreationKind.Countdown;
        var timed = countdown || kind == TodoCreationKind.Alarm;
        var level = initial is null && timed ? ReminderLevel.Strong : initialLevel;
        var dialog = Create(owner, title, 560, 390);
        dialog.SizeToContent = SizeToContent.Height;
        var panel = new StackPanel { Margin = new Thickness(22, 20, 22, 18) };
        if (titleInput is not null)
        {
            var titleLabel = new Label { Content = "标题（可选）", Target = titleInput, Padding = new Thickness(0) };
            panel.Children.Add(titleLabel);
            panel.Children.Add(titleInput);
            dialog.Loaded += (_, _) => { titleInput.Focus(); titleInput.SelectAll(); };
        }

        panel.Children.Add(new TextBlock { Text = "提醒时间（精确到秒）", FontWeight = FontWeights.SemiBold });
        var editor = new ReminderTimeEditor(value) { Margin = new Thickness(0, 12, 0, 10) };
        panel.Children.Add(editor);
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, MinHeight = 20, Margin = new Thickness(0, 0, 0, 6) };
        error.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
        editor.ValueChanged += (_, _) => error.Text = string.Empty;
        var quickActions = new WrapPanel { Margin = new Thickness(0, 0, 0, 2) };
        panel.Children.Add(quickActions);

        void AddDuration(TimeSpan duration)
        {
            error.Text = editor.Add(duration) ? string.Empty : "请检查提醒时间或缩短要增加的时长。";
        }

        if (countdown)
        {
            AddQuickAction(quickActions, "当前时间", () =>
            {
                anchor = ToWholeSecond(DateTimeOffset.Now);
                anchorReset = true;
                editor.SetValue(anchor.LocalDateTime);
                error.Text = string.Empty;
            });
            AddQuickAction(quickActions, "+4分钟", () => AddDuration(TimeSpan.FromMinutes(4)));
            AddQuickAction(quickActions, "+9分钟", () => AddDuration(TimeSpan.FromMinutes(9)));
        }
        else if (timed)
        {
            AddQuickAction(quickActions, "+10分钟", () => AddDuration(TimeSpan.FromMinutes(10)));
            AddQuickAction(quickActions, "+30分钟", () => AddDuration(TimeSpan.FromMinutes(30)));
            AddQuickAction(quickActions, "+1小时", () => AddDuration(TimeSpan.FromHours(1)));
        }
        else
        {
            foreach (var (preset, label) in ReminderPresets())
            {
                var button = AddQuickAction(quickActions, label, () =>
                {
                    editor.SetValue(SnoozePlanner.GetDue(preset, DateTimeOffset.Now).LocalDateTime);
                    error.Text = string.Empty;
                });
                button.ToolTip = "计算快捷时间";
                button.ToolTipOpening += (_, _) =>
                    button.ToolTip = $"设置为 {SnoozePlanner.GetDue(preset, DateTimeOffset.Now).LocalDateTime:yyyy-MM-dd HH:mm:ss}";
            }
        }

        if (timed && settings is not null)
        {
            var presets = ((countdown ? settings.CountdownDurationPresetsSeconds : settings.AlarmDurationPresetsSeconds) ?? [])
                .Where(seconds => seconds > 0).Take(AppSettings.MaxReminderDurationPresets).ToList();
            var customActions = new WrapPanel { Margin = new Thickness(0, 0, 0, 2) };
            panel.Children.Add(customActions);

            Button RefreshDurationActions()
            {
                customActions.Children.Clear();
                foreach (var seconds in presets)
                {
                    var duration = TimeSpan.FromSeconds(seconds);
                    AddQuickAction(customActions, FormatDuration(duration, countdown), () => AddDuration(duration));
                }
                var manage = AddQuickAction(customActions, "管理快捷时长", () =>
                {
                    var edited = PromptForDurationPresets(dialog, countdown, presets);
                    if (edited is null || edited.SequenceEqual(presets))
                        return;

                    presets = edited;
                    if (countdown)
                        settings.CountdownDurationPresetsSeconds = edited;
                    else
                        settings.AlarmDurationPresetsSeconds = edited;
                    RefreshDurationActions().Focus();
                    onPresetsChanged?.Invoke();
                });
                manage.ToolTip = "添加、编辑或删除自定义时长";
                return manage;
            }

            RefreshDurationActions();
        }

        panel.Children.Add(error);
        var levelLabel = new TextBlock { Text = "提醒强度", Margin = new Thickness(0, 0, 0, 4) };
        levelLabel.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        panel.Children.Add(levelLabel);
        var levels = new UniformGrid { Columns = 2, Rows = 2, Margin = new Thickness(0, 0, 0, 12) };
        var weak = LevelButton("弱提醒", "窗口边框柔和呼吸数秒，不发送系统通知。", level == ReminderLevel.Weak);
        var normal = LevelButton("普通提醒", "窗口边框闪动，不弹出新的提醒窗口。", level == ReminderLevel.Normal);
        var strong = LevelButton("强提醒", "打开置顶提醒窗口，但不抢夺键盘焦点。", level == ReminderLevel.Strong);
        var ultra = LevelButton("超强提醒", "打开置顶大提醒并持续闪动，直到处理。", level == ReminderLevel.Ultra);
        weak.GroupName = normal.GroupName = strong.GroupName = ultra.GroupName = $"TodoLevel{Guid.NewGuid():N}";
        levels.Children.Add(weak); levels.Children.Add(normal); levels.Children.Add(strong); levels.Children.Add(ultra);
        panel.Children.Add(levels);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        if (allowClear)
        {
            var clear = StyledButton("清除提醒", false);
            clear.Click += (_, _) => { dialog.Tag = new TodoReminderSelection(null, initialLevel); dialog.DialogResult = true; };
            buttons.Children.Add(clear);
        }
        var cancel = StyledButton("取消", false); cancel.IsCancel = true; cancel.Margin = new Thickness(8, 0, 0, 0);
        var accept = StyledButton("确定", true); accept.IsDefault = true; accept.Margin = new Thickness(8, 0, 0, 0);
        accept.Click += (_, _) =>
        {
            if (!editor.TryGetValue(out var selected))
            {
                error.Text = "请输入有效的日期和时间。";
                return;
            }
            DateTimeOffset due;
            var timeChanged = initial is null || ToWholeSecond(initial.Value).LocalDateTime != selected;
            try
            {
                due = !timeChanged && initial is { } existing
                    ? existing
                    : new DateTimeOffset(DateTime.SpecifyKind(selected, DateTimeKind.Local));
            }
            catch (ArgumentException)
            {
                error.Text = "提醒时间超出可用范围。";
                return;
            }
            var selectedLevel = weak.IsChecked == true ? ReminderLevel.Weak
                : strong.IsChecked == true ? ReminderLevel.Strong
                : ultra.IsChecked == true ? ReminderLevel.Ultra
                : ReminderLevel.Normal;
            long? duration = countdown && (anchorReset || timeChanged)
                ? TodoPlanner.GetCountdownDurationSeconds(due, anchor)
                : null;
            dialog.Tag = new TodoReminderSelection(due, selectedLevel, duration);
            dialog.DialogResult = true;
        };
        buttons.Children.Add(cancel); buttons.Children.Add(accept);
        panel.Children.Add(buttons);
        SetContent(dialog, panel);
        return dialog.ShowDialog() == true && dialog.Tag is TodoReminderSelection selection ? selection : null;
    }

    internal static DateTimeOffset? PromptForSnoozeTime(Window owner)
    {
        var dialog = Create(owner, "选择稍后提醒时间", 440, 230);
        dialog.SizeToContent = SizeToContent.Height;
        var panel = new StackPanel { Margin = new Thickness(22, 16, 22, 18) };
        var editor = new ReminderTimeEditor(DateTime.Now.AddMinutes(5));
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        error.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
        editor.ValueChanged += (_, _) => error.Text = string.Empty;
        panel.Children.Add(editor);
        panel.Children.Add(error);

        DateTimeOffset? due = null;
        var actions = ButtonRow(dialog, () =>
        {
            if (!editor.TryGetValue(out var time))
            {
                error.Text = "请输入有效的日期和时间。";
                return false;
            }

            var selected = new DateTimeOffset(time);
            if (selected <= DateTimeOffset.Now)
            {
                error.Text = "稍后提醒时间须晚于当前时间。";
                return false;
            }
            due = selected;
            return true;
        }, 0, acceptText: "设置提醒");
        actions.Margin = new Thickness(0, 12, 0, 0);
        panel.Children.Add(actions);
        SetContent(dialog, panel);
        return dialog.ShowDialog() == true ? due : null;
    }

    private static DateTimeOffset ToWholeSecond(DateTimeOffset value) =>
        new(value.Ticks - value.Ticks % TimeSpan.TicksPerSecond, value.Offset);

    public static bool Confirm(Window owner, string title, string message, bool danger = false) =>
        ShowMessage(owner, title, message, danger, dismissOnly: false);

    internal static void ShowNotice(Window owner, string title, string message) =>
        ShowMessage(owner, title, message, danger: false, dismissOnly: true);

    private static bool ShowMessage(Window owner, string title, string message, bool danger, bool dismissOnly)
    {
        var dialog = Create(owner, title, 440, 215);
        var panel = CreatePanel();
        panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(42) });
        var text = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        text.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        panel.Children.Add(text);
        var buttons = ButtonRow(dialog, () => true, 1, dismissOnly ? null : "取消", danger ? "删除" : "确定");
        if (danger && buttons.Children[1] is Button accept) accept.SetResourceReference(Control.BackgroundProperty, "DangerBrush");
        panel.Children.Add(buttons);
        SetContent(dialog, panel);
        return dialog.ShowDialog() == true;
    }
    public static bool ConfirmParentCompletion(Window owner, string parentTitle)
    {
        var dialog = Create(owner, "子待办已全部完成", 440, 230);
        var panel = CreatePanel();
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(42) });
        var title = new TextBlock { Text = "恭喜完成这一阶段", FontSize = 18, FontWeight = FontWeights.SemiBold };
        panel.Children.Add(title);
        var message = new TextBlock { Text = $"“{parentTitle}”的所有子待办都已完成。\n是否同时完成父待办？", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 14) };
        message.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        Grid.SetRow(message, 1);
        panel.Children.Add(message);
        panel.Children.Add(ButtonRow(dialog, () => true, 2, "暂不", "完成父待办"));
        SetContent(dialog, panel);
        return dialog.ShowDialog() == true;
    }

    private static Window Create(Window owner, string title, double width, double height)
    {
        var dialog = new Window { Owner = owner, Title = title, Width = width, Height = height, WindowStartupLocation = WindowStartupLocation.CenterOwner, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, MinWidth = 420, MinHeight = 230, ShowInTaskbar = false };
        dialog.SetResourceReference(Control.BackgroundProperty, "CardBrush");
        return dialog;
    }

    private static void SetContent(Window dialog, UIElement content)
    {
        dialog.Height += 40;
        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(40) });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var header = new Grid();
        header.SetResourceReference(Panel.BackgroundProperty, "MutedSurfaceBrush");
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        var title = new TextBlock
        {
            Text = dialog.Title,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = dialog.Title,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(16, 0, 8, 0)
        };
        title.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        header.Children.Add(title);
        var close = new Button { Content = "\uE711", ToolTip = "关闭" };
        close.SetResourceReference(FrameworkElement.StyleProperty, "IconButtonStyle");
        close.Click += (_, _) => dialog.Close();
        Grid.SetColumn(close, 1);
        header.Children.Add(close);
        header.MouseLeftButtonDown += (_, args) => { if (args.LeftButton == MouseButtonState.Pressed) dialog.DragMove(); };
        layout.Children.Add(header);
        Grid.SetRow(content, 1);
        layout.Children.Add(content);
        var surface = new Border
        {
            BorderThickness = new Thickness(1),
            Child = layout
        };
        surface.SetResourceReference(Border.BackgroundProperty, "CardBrush");
        surface.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        dialog.Content = surface;
        dialog.ContentRendered += (_, _) => UiMotion.SlideIn(layout, 8, 270);
        dialog.Loaded += (_, _) =>
        {
            var result = NativeMethods.ApplyBackdrop(dialog, surface, ((App)Application.Current).MaterialEnabled, 235);
            if (!result.Applied)
            {
                dialog.SetResourceReference(Control.BackgroundProperty, "CardBrush");
                surface.SetResourceReference(Border.BackgroundProperty, "CardBrush");
            }
        };
    }
    private static Grid CreatePanel() => new() { Margin = new Thickness(22, 20, 22, 18) };

    private static StackPanel ButtonRow(Window dialog, Func<bool> canAccept, int row, string? cancelText = "取消", string acceptText = "确定")
    {
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        if (cancelText is not null)
        {
            var cancel = StyledButton(cancelText, false);
            cancel.IsCancel = true;
            buttons.Children.Add(cancel);
        }
        var accept = StyledButton(acceptText, true); accept.IsDefault = true; accept.Margin = new Thickness(8, 0, 0, 0);
        accept.IsCancel = cancelText is null;
        accept.Click += (_, _) => { if (canAccept()) dialog.DialogResult = true; };
        buttons.Children.Add(accept);
        Grid.SetRow(buttons, row);
        return buttons;
    }

    private static Button StyledButton(string text, bool primary)
    {
        var button = new Button { Content = text, MinWidth = 82, Height = 34 };
        button.SetResourceReference(FrameworkElement.StyleProperty, primary ? "CommandButtonStyle" : "SecondaryButtonStyle");
        return button;
    }

    private static IEnumerable<(SnoozePreset Preset, string Label)> ReminderPresets() =>
    [
        (SnoozePreset.OneHour, "一小时后"),
        (SnoozePreset.TwoHours, "两小时后"),
        (SnoozePreset.TomorrowMorning, "明早"),
        (SnoozePreset.TomorrowNoon, "明午"),
        (SnoozePreset.TomorrowEvening, "明晚")
    ];

    private static Button AddQuickAction(Panel actions, string text, Action apply)
    {
        var button = StyledButton(text, false);
        button.MinWidth = 84;
        button.Margin = new Thickness(0, 0, 6, 6);
        button.Click += (_, _) => apply();
        actions.Children.Add(button);
        return button;
    }

    internal static string FormatDuration(TimeSpan duration, bool countdown)
    {
        var parts = new List<string>(3);
        var minutes = countdown ? (int)duration.TotalMinutes : duration.Minutes;
        if (!countdown && duration.TotalHours >= 1)
            parts.Add($"{(int)duration.TotalHours}小时");
        if (minutes > 0)
            parts.Add($"{minutes}分钟");
        if (duration.Seconds > 0)
            parts.Add($"{duration.Seconds}秒");
        return "+" + string.Concat(parts);
    }

    internal static List<int>? PromptForDurationPresets(Window owner, bool countdown, IReadOnlyList<int> presets,
        IReadOnlyList<int>? defaults = null)
    {
        var mode = countdown ? "倒计时" : "闹钟";
        var dialog = Create(owner, mode + (defaults is null ? "快捷时长" : "快捷延期"), 460, 320);
        dialog.SizeToContent = SizeToContent.Height;
        var panel = CreatePanel();
        var units = countdown ? new[] { "分钟", "秒" } : new[] { "小时", "分钟", "秒" };
        var rows = new StackPanel();
        var fields = new List<(Grid Row, TextBox[] Inputs, Button Delete)>();
        var add = StyledButton("新增时长", false);
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, MinHeight = 20, Margin = new Thickness(0, 8, 0, 4) };
        error.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");

        Grid CreateRow()
        {
            var row = new Grid();
            foreach (var unit in units)
                row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82) });
            return row;
        }

        var content = new StackPanel();
        panel.Children.Add(content);
        var headings = CreateRow();
        for (var column = 0; column < units.Length; column++)
        {
            var label = new TextBlock { Text = units[column], Margin = new Thickness(0, 0, 8, 6) };
            label.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            Grid.SetColumn(label, column);
            headings.Children.Add(label);
        }
        // Keep the heading aligned with the fields when the vertical scrollbar appears.
        headings.Margin = new Thickness(0, 0, SystemParameters.VerticalScrollBarWidth, 0);
        content.Children.Add(headings);
        content.Children.Add(new ScrollViewer
        {
            Content = rows,
            MaxHeight = Math.Clamp(SystemParameters.WorkArea.Height - 210, 100, 310),
            VerticalScrollBarVisibility = ScrollBarVisibility.Visible,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        });

        void UpdateFieldNames(int first = 0)
        {
            for (var index = first; index < fields.Count; index++)
            {
                for (var column = 0; column < units.Length; column++)
                    System.Windows.Automation.AutomationProperties.SetName(fields[index].Inputs[column], $"时长 {index + 1}，{units[column]}");
                System.Windows.Automation.AutomationProperties.SetName(fields[index].Delete, $"删除时长 {index + 1}");
            }
        }

        TextBox AddSlot(int seconds)
        {
            var row = CreateRow();
            var parts = DurationParts(seconds, countdown);
            var inputs = new TextBox[units.Length];
            for (var column = 0; column < inputs.Length; column++)
            {
                var input = new TextBox
                {
                    Text = seconds == 0 ? string.Empty : parts[column].ToString(),
                    Height = 34,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    Padding = new Thickness(8, 0, 8, 0),
                    Margin = new Thickness(0, 0, 8, 6)
                };
                input.TextChanged += (_, _) => error.Text = string.Empty;
                Grid.SetColumn(input, column);
                row.Children.Add(input);
                inputs[column] = input;
            }

            var delete = StyledButton("删除", false);
            delete.Margin = new Thickness(0, 0, 0, 6);
            delete.Click += (_, _) =>
            {
                error.Text = string.Empty;
                if (defaults is null)
                {
                    foreach (var input in inputs) input.Clear();
                    inputs[0].Focus();
                    return;
                }

                var index = fields.FindIndex(field => field.Row == row);
                fields.RemoveAt(index);
                rows.Children.Remove(row);
                UpdateFieldNames(index);
                var next = index < fields.Count ? fields[index].Inputs[0] : (Control)add;
                next.Focus();
            };
            Grid.SetColumn(delete, units.Length);
            row.Children.Add(delete);
            rows.Children.Add(row);
            fields.Add((row, inputs, delete));
            UpdateFieldNames(fields.Count - 1);
            return inputs[0];
        }

        if (defaults is null)
        {
            for (var index = 0; index < AppSettings.MaxReminderDurationPresets; index++)
                AddSlot(index < presets.Count ? presets[index] : 0);
        }
        else
        {
            foreach (var seconds in presets) AddSlot(seconds);
            var commands = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            add.Click += (_, _) =>
            {
                var input = AddSlot(0);
                input.Focus();
                input.BringIntoView();
            };
            commands.Children.Add(add);
            var reset = StyledButton("恢复默认", false);
            reset.Margin = new Thickness(8, 0, 0, 0);
            reset.Click += (_, _) =>
            {
                rows.Children.Clear();
                fields.Clear();
                foreach (var seconds in defaults) AddSlot(seconds);
                error.Text = string.Empty;
            };
            commands.Children.Add(reset);
            content.Children.Add(commands);
        }

        content.Children.Add(error);
        List<int>? result = null;
        var buttons = ButtonRow(dialog, () =>
        {
            var next = new List<int>();
            foreach (var (_, inputs, _) in fields)
            {
                if (inputs.All(input => string.IsNullOrWhiteSpace(input.Text)))
                {
                    if (defaults is null) continue;
                    error.Text = "请输入快捷时长，或删除这一项。";
                    inputs[0].Focus();
                    return false;
                }

                long seconds = 0;
                for (var column = 0; column < inputs.Length; column++)
                {
                    var max = column == 0 ? int.MaxValue : 59;
                    if (!TryPart(inputs[column].Text, max, out var part))
                    {
                        error.Text = $"请输入有效的{units[column]}。";
                        inputs[column].Focus();
                        return false;
                    }
                    seconds = seconds * 60 + part;
                }
                if (seconds is <= 0 or > int.MaxValue)
                {
                    error.Text = seconds <= 0 ? "快捷时长须大于 0 秒。" : "快捷时长超出可用范围。";
                    inputs[0].Focus();
                    return false;
                }
                next.Add((int)seconds);
            }
            result = next;
            return true;
        }, 0, acceptText: "保存");
        content.Children.Add(buttons);
        SetContent(dialog, panel);
        return dialog.ShowDialog() == true ? result : null;
    }


    private static int[] DurationParts(int seconds, bool countdown) =>
        countdown ? [seconds / 60, seconds % 60] : [seconds / 3600, seconds / 60 % 60, seconds % 60];
    private static RadioButton LevelButton(string text, string toolTip, bool selected)
    {
        var button = new RadioButton { Content = text, ToolTip = toolTip, IsChecked = selected };
        button.SetResourceReference(FrameworkElement.StyleProperty, "ReminderLevelOptionStyle");
        button.Checked += (_, _) =>
        {
            if (!UiMotion.Enabled) return;
            var scale = new ScaleTransform(0.96, 0.96);
            button.RenderTransformOrigin = new Point(0.5, 0.5);
            button.RenderTransform = scale;
            var easing = new BackEase { Amplitude = 0.16, EasingMode = EasingMode.EaseOut };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.96, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = easing });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.96, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = easing });
        };
        return button;
    }

    private static bool TryPart(string text, int max, out int value) =>
        int.TryParse(string.IsNullOrWhiteSpace(text) ? "0" : text, out value) && value >= 0 && value <= max;
}
