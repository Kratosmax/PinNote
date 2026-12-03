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

internal readonly record struct TodoReminderSelection(DateTimeOffset? Due, ReminderLevel Level);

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

    public static (string Title, DateTimeOffset Due, ReminderLevel Level)? PromptForNewReminder(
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
            ? (string.IsNullOrWhiteSpace(titleInput.Text) ? name : titleInput.Text.Trim(), due, reminder.Level)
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
        var now = DateTime.Now;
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
                editor.SetValue(DateTime.Now);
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
            try
            {
                due = new DateTimeOffset(DateTime.SpecifyKind(selected, DateTimeKind.Local));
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
            dialog.Tag = new TodoReminderSelection(due, selectedLevel);
            dialog.DialogResult = true;
        };
        buttons.Children.Add(cancel); buttons.Children.Add(accept);
        panel.Children.Add(buttons);
        SetContent(dialog, panel);
        return dialog.ShowDialog() == true && dialog.Tag is TodoReminderSelection selection ? selection : null;
    }

    public static bool Confirm(Window owner, string title, string message, bool danger = false)
    {
        var dialog = Create(owner, title, 440, 215);
        var panel = CreatePanel();
        panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(42) });
        var text = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        text.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        panel.Children.Add(text);
        var buttons = ButtonRow(dialog, () => true, 1, "取消", danger ? "删除" : "确定");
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
        dialog.SetResourceReference(Control.BackgroundProperty, "SurfaceRaisedBrush");
        return dialog;
    }

    private static void SetContent(Window dialog, UIElement content)
    {
        dialog.Height += 40;
        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(40) });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var header = new Grid { Background = new SolidColorBrush(Color.FromArgb(12, 0, 0, 0)) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        header.Children.Add(new TextBlock { Text = dialog.Title, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 8, 0) });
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
            Background = (Brush)Application.Current.FindResource("SurfaceRaisedBrush"),
            BorderBrush = (Brush)Application.Current.FindResource("BorderBrush"),
            BorderThickness = new Thickness(1),
            Child = layout
        };
        dialog.Content = surface;
        dialog.Loaded += (_, _) => NativeMethods.ApplyBackdrop(dialog, surface, ((App)Application.Current).MaterialEnabled, 235);
    }
    private static Grid CreatePanel() => new() { Margin = new Thickness(22, 20, 22, 18) };

    private static StackPanel ButtonRow(Window dialog, Func<bool> canAccept, int row, string cancelText = "取消", string acceptText = "确定")
    {
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = StyledButton(cancelText, false); cancel.IsCancel = true;
        var accept = StyledButton(acceptText, true); accept.IsDefault = true; accept.Margin = new Thickness(8, 0, 0, 0);
        accept.Click += (_, _) => { if (canAccept()) dialog.DialogResult = true; };
        buttons.Children.Add(cancel); buttons.Children.Add(accept);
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

    private static string FormatDuration(TimeSpan duration, bool countdown)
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

    private static List<int>? PromptForDurationPresets(Window owner, bool countdown, IReadOnlyList<int> presets)
    {
        var dialog = Create(owner, countdown ? "倒计时快捷时长" : "闹钟快捷时长", 460, 320);
        dialog.SizeToContent = SizeToContent.Height;
        var panel = CreatePanel();
        var units = countdown ? new[] { "分钟", "秒" } : new[] { "小时", "分钟", "秒" };
        foreach (var unit in units)
        {
            panel.ColumnDefinitions.Add(new ColumnDefinition());
            var heading = new TextBlock { Text = unit, Margin = new Thickness(0, 0, 8, 4) };
            heading.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            Grid.SetColumn(heading, panel.ColumnDefinitions.Count - 1);
            panel.Children.Add(heading);
        }
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var fields = new List<TextBox[]>();
        for (var index = 0; index < AppSettings.MaxReminderDurationPresets; index++)
        {
            var row = panel.RowDefinitions.Count;
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var seconds = index < presets.Count ? presets[index] : 0;
            int[] parts = countdown ? [seconds / 60, seconds % 60] : [seconds / 3600, seconds / 60 % 60, seconds % 60];
            var inputs = new TextBox[units.Length];
            for (var column = 0; column < units.Length; column++)
            {
                var input = new TextBox
                {
                    Text = seconds == 0 ? string.Empty : parts[column].ToString(),
                    Height = 34,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    Padding = new Thickness(8, 0, 8, 0),
                    Margin = new Thickness(0, 0, 8, 6)
                };
                System.Windows.Automation.AutomationProperties.SetName(input, $"时长 {row}，{units[column]}");
                Grid.SetRow(input, row);
                Grid.SetColumn(input, column);
                panel.Children.Add(input);
                inputs[column] = input;
            }
            fields.Add(inputs);

            var delete = StyledButton("删除", false);
            delete.Margin = new Thickness(0, 0, 0, 6);
            delete.Click += (_, _) =>
            {
                foreach (var input in inputs)
                    input.Clear();
                inputs[0].Focus();
            };
            Grid.SetRow(delete, row);
            Grid.SetColumn(delete, units.Length);
            panel.Children.Add(delete);
        }

        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, MinHeight = 20, Margin = new Thickness(0, 2, 0, 4) };
        error.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
        Grid.SetRow(error, panel.RowDefinitions.Count);
        Grid.SetColumnSpan(error, panel.ColumnDefinitions.Count);
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panel.Children.Add(error);

        List<int>? result = null;
        var buttons = ButtonRow(dialog, () =>
        {
            var next = new List<int>();
            foreach (var inputs in fields)
            {
                if (inputs.All(input => string.IsNullOrWhiteSpace(input.Text)))
                    continue;

                long seconds = 0;
                for (var column = 0; column < inputs.Length; column++)
                {
                    var input = inputs[column];
                    var max = column == 0 ? int.MaxValue : 59;
                    if (!TryPart(input.Text, max, out var part))
                    {
                        error.Text = $"请输入有效的{units[column]}。";
                        input.Focus();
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
        }, panel.RowDefinitions.Count, acceptText: "保存");
        Grid.SetColumnSpan(buttons, panel.ColumnDefinitions.Count);
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panel.Children.Add(buttons);
        SetContent(dialog, panel);
        return dialog.ShowDialog() == true ? result : null;
    }
    private static RadioButton LevelButton(string text, string toolTip, bool selected)
    {
        var button = new RadioButton { Content = text, ToolTip = toolTip, IsChecked = selected };
        button.SetResourceReference(FrameworkElement.StyleProperty, "ReminderLevelOptionStyle");
        button.Checked += (_, _) =>
        {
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
