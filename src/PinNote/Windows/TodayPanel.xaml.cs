using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PinNote.Core.Models;
using PinNote.Core.Reminders;

namespace PinNote.Windows;

public sealed partial class TodayPanel : UserControl
{
    private const int DayCount = 7;
    private const double SwipeThreshold = 38;
    private static readonly CultureInfo Chinese = CultureInfo.GetCultureInfo("zh-CN");
    private static readonly string[] Weekdays = ["日", "一", "二", "三", "四", "五", "六"];
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _dateRefresh = new(DispatcherPriority.Background);
    private readonly RadioButton[] _dayButtons = new RadioButton[DayCount];
    private DateOnly _today = DateOnly.FromDateTime(DateTime.Today);
    private DateOnly _selectedDate;
    private DateOnly _firstDate;
    private NoteSnapshot? _snapshot;
    private Func<NoteDocument, string>? _preview;
    private List<TimelineRow> _rows = [];
    private Guid? _selectedTimerId;
    private TodoItem? _focusedTimer;
    private NoteDocument? _note;
    private (Guid Id, string Rtf, Func<NoteDocument, string> Preview)? _notePreviewKey;
    private Point? _dragOrigin;
    private Point? _touchOrigin;
    private bool _mouseDragging;
    private bool? _compact;
    private double _lastProgress = double.NaN;

    public TodayPanel()
    {
        InitializeComponent();
        _selectedDate = _today;
        _firstDate = ShiftDate(_today, -2);
        var dayStyle = (Style)FindResource("TodayDayButton");
        var groupName = Guid.NewGuid().ToString("N");
        for (var index = 0; index < _dayButtons.Length; index++)
        {
            var content = new StackPanel();
            content.Children.Add(new TextBlock { FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center });
            content.Children.Add(new TextBlock { FontSize = 19, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center });
            var button = new RadioButton { Style = dayStyle, GroupName = groupName, Margin = new Thickness(3, 0, 3, 0), Content = content };
            button.Click += Day_Click;
            _dayButtons[index] = button;
            DateButtons.Children.Add(button);
        }

        TimerDelay.Content = "时间";
        _timer.Tick += Timer_Tick;
        _dateRefresh.Tick += DateRefresh_Tick;
        Loaded += (_, _) => UpdateVisibleState();
        Unloaded += (_, _) => StopTimers();
        IsVisibleChanged += (_, _) => UpdateVisibleState();
        UpdateDateHeader();
        RenderTimer(DateTimeOffset.Now);
        UpdateNote();
    }

    internal event Action<TodoItem>? EditTodoRequested;
    internal event Action<TodoItem>? ToggleTodoRequested;
    internal event Action<TodoItem>? AddChildRequested;
    internal event Action<NoteDocument>? OpenNoteRequested;
    internal event Action<TodoItem, TodoQuickDelayEventArgs>? QuickDelayRequested;
    internal event Action<TodoItem>? ToggleCountdownPauseRequested;
    internal event Action? OpenNotesRequested;

    internal void Refresh(NoteSnapshot snapshot, Func<NoteDocument, string> preview)
    {
        _snapshot = snapshot;
        _preview = preview;
        var now = DateTimeOffset.Now;
        UpdateToday(now);
        RefreshTimeline(now);
        RenderTimer(now);
        UpdateNote();
        ScheduleDateRefresh(now);
    }

    private void UpdateVisibleState()
    {
        if (!IsLoaded || !IsVisible)
        {
            StopTimers();
            return;
        }

        var now = DateTimeOffset.Now;
        if (UpdateToday(now)) RefreshTimeline(now);
        RenderTimer(now);
        ScheduleDateRefresh(now);
    }

    private void StopTimers()
    {
        _timer.Stop();
        _dateRefresh.Stop();
    }

    private void ScheduleDateRefresh(DateTimeOffset now)
    {
        _dateRefresh.Stop();
        if (!IsLoaded || !IsVisible || _timer.IsEnabled) return;
        var nextMidnight = new DateTimeOffset(now.LocalDateTime.Date.AddDays(1));
        _dateRefresh.Interval = TimeSpan.FromMilliseconds(Math.Max(250, (nextMidnight - now).TotalMilliseconds));
        _dateRefresh.Start();
    }

    private void DateRefresh_Tick(object? sender, EventArgs e) => UpdateVisibleState();

    private bool UpdateToday(DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(now.LocalDateTime);
        if (today == _today) return false;
        if (_selectedDate == _today)
        {
            _selectedDate = today;
            _firstDate = ShiftDate(today, -2);
        }

        _today = today;
        UpdateDateHeader();
        PositionDateIndicator(false);
        return true;
    }

    private void PreviousDay_Click(object sender, RoutedEventArgs e) => SelectDate(ShiftDate(_selectedDate, -1));
    private void NextDay_Click(object sender, RoutedEventArgs e) => SelectDate(ShiftDate(_selectedDate, 1));

    private void Day_Click(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: DateOnly date }) SelectDate(date);
    }

    private void SelectDate(DateOnly date, bool focusDate = false)
    {
        if (date != _selectedDate)
        {
            var direction = date > _selectedDate ? 1 : -1;
            var previousFirstDate = _firstDate;
            _selectedDate = date;
            if (date < _firstDate || date.DayNumber >= _firstDate.DayNumber + DayCount)
                _firstDate = ShiftDate(date, date < _firstDate ? -1 : 1 - DayCount);
            UpdateDateHeader();
            PositionDateIndicator(_firstDate == previousFirstDate);
            RefreshTimeline(DateTimeOffset.Now);
            UiMotion.SlideIn(TimelineRows, direction * 9, horizontal: true);
        }

        if (focusDate) _dayButtons[_selectedDate.DayNumber - _firstDate.DayNumber].Focus();
    }

    private void UpdateDateHeader()
    {
        _firstDate = DateOnly.FromDayNumber(Math.Clamp(_firstDate.DayNumber, 0, DateOnly.MaxValue.DayNumber - DayCount + 1));
        DateLabel.Text = _selectedDate.ToString("M月d日 dddd", Chinese);
        DayHeading.Text = (_selectedDate.DayNumber - _today.DayNumber) switch
        {
            -1 => "昨天",
            0 => "今天",
            1 => "明天",
            _ => $"周{Weekdays[(int)_selectedDate.DayOfWeek]}"
        };
        TimelineDate.Text = _selectedDate.ToString("yyyy年M月d日", Chinese);

        for (var index = 0; index < _dayButtons.Length; index++)
        {
            var date = _firstDate.AddDays(index);
            var button = _dayButtons[index];
            var content = (StackPanel)button.Content;
            ((TextBlock)content.Children[0]).Text = date == _today ? "今" : Weekdays[(int)date.DayOfWeek];
            ((TextBlock)content.Children[1]).Text = date.Day.ToString(CultureInfo.InvariantCulture);
            button.Tag = date;
            button.IsChecked = date == _selectedDate;
            var accessibleDate = date.ToString("yyyy年M月d日 dddd", Chinese);
            AutomationProperties.SetName(button, accessibleDate);
            button.ToolTip = accessibleDate;
        }
    }

    private void DateStrip_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged) return;
        // The timeline scrollbar can change the strip width during a date transition.
        PositionDateIndicator(DateIndicatorOffset.HasAnimatedProperties);
    }

    private void PositionDateIndicator(bool animate)
    {
        var slot = DateStrip.ActualWidth / DayCount;
        DateIndicator.Width = Math.Max(0, slot - 6);
        UiMotion.Move(DateIndicatorOffset, slot * (_selectedDate.DayNumber - _firstDate.DayNumber), 0, animate ? 285 : 0);
    }

    private void DateStrip_KeyDown(object sender, KeyEventArgs e)
    {
        var date = e.Key switch
        {
            Key.Left => ShiftDate(_selectedDate, -1),
            Key.Right => ShiftDate(_selectedDate, 1),
            Key.PageUp => ShiftDate(_selectedDate, -DayCount),
            Key.PageDown => ShiftDate(_selectedDate, DayCount),
            Key.Home => _today,
            _ => (DateOnly?)null
        };
        if (date is not { } target) return;
        SelectDate(target, focusDate: true);
        e.Handled = true;
    }

    private void DateStrip_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Shift) == 0 || e.Delta == 0) return;
        SelectDate(ShiftDate(_selectedDate, -Math.Sign(e.Delta)));
        e.Handled = true;
    }

    private void DateStrip_MouseDown(object sender, MouseButtonEventArgs e) => _dragOrigin = e.GetPosition(DateStrip);

    private void DateStrip_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            _dragOrigin = null;
            return;
        }
        if (_dragOrigin is not { } start || _mouseDragging) return;
        var delta = e.GetPosition(DateStrip) - start;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance || Math.Abs(delta.X) <= Math.Abs(delta.Y)) return;
        _mouseDragging = DateStrip.CaptureMouse();
    }

    private void DateStrip_MouseUp(object sender, MouseButtonEventArgs e)
    {
        var start = _dragOrigin;
        _dragOrigin = null;
        if (!_mouseDragging) return;
        _mouseDragging = false;
        DateStrip.ReleaseMouseCapture();
        if (start is { } origin) ApplySwipe(e.GetPosition(DateStrip).X - origin.X);
        e.Handled = true;
    }

    private void DateStrip_TouchDown(object sender, TouchEventArgs e) => _touchOrigin = e.GetTouchPoint(DateStrip).Position;

    private void DateStrip_TouchMove(object sender, TouchEventArgs e)
    {
        if (_touchOrigin is not { } start) return;
        var delta = e.GetTouchPoint(DateStrip).Position - start;
        if (Math.Abs(delta.X) < SwipeThreshold || Math.Abs(delta.X) <= Math.Abs(delta.Y)) return;
        _touchOrigin = null;
        ApplySwipe(delta.X);
        e.Handled = true;
    }

    private void ApplySwipe(double distance)
    {
        if (Math.Abs(distance) < SwipeThreshold) return;
        var days = Math.Clamp((int)Math.Round(Math.Abs(distance) / Math.Max(SwipeThreshold, DateStrip.ActualWidth / DayCount)), 1, DayCount);
        SelectDate(ShiftDate(_selectedDate, -Math.Sign(distance) * days));
    }

    private static DateOnly ShiftDate(DateOnly date, int days) =>
        DateOnly.FromDayNumber(Math.Clamp(date.DayNumber + days, 0, DateOnly.MaxValue.DayNumber));

    private void RefreshTimeline(DateTimeOffset now)
    {
        var groups = _snapshot?.TodoGroups.ToDictionary(group => group.Id, group => group.Name) ?? [];
        var live = _snapshot?.TodoItems.Where(item => item.DeletedAt is null).ToArray() ?? [];
        var all = live.ToDictionary(item => item.Id);
        var items = live.Where(item => AppearsOnSelectedDate(item, now))
            .OrderBy(item => item.ReminderAt ?? DateTimeOffset.MaxValue)
            .ThenBy(item => item.SortOrder).ThenBy(item => item.Title, StringComparer.CurrentCulture).ThenBy(item => item.Id)
            .ToArray();
        var existing = _rows.ToDictionary(row => row.Item.Id);
        var matchingIds = items.Select(item => item.Id).ToHashSet();
        var children = items.ToLookup(item => item.ParentId);
        var pending = new Stack<TodoItem>(items.Where(item => item.ParentId is not { } id || !matchingIds.Contains(id)).Reverse());
        var rows = new List<TimelineRow>(items.Length);
        while (pending.TryPop(out var item))
        {
            var row = existing.GetValueOrDefault(item.Id) ?? new TimelineRow(item);
            var group = groups.GetValueOrDefault(item.GroupId, "未分组");
            var parentTitle = item.ParentId is { } parentId && all.TryGetValue(parentId, out var parent) ? parent.Title : null;
            row.Update(item, group, parentTitle, now);
            rows.Add(row);
            foreach (var child in children[item.Id].Reverse()) pending.Push(child);
        }

        if (!_rows.SequenceEqual(rows))
        {
            _rows = rows;
            TimelineRows.ItemsSource = _rows;
        }

        Counts.Text = items.Length == 0 ? string.Empty : $"{items.Count(item => !item.IsCompleted)} 项待完成";
        TimelineEmpty.Visibility = items.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private bool AppearsOnSelectedDate(TodoItem item, DateTimeOffset now)
    {
        if (item.ReminderAt is not { } due) return _selectedDate == _today;
        var dueDate = DateOnly.FromDateTime(due.LocalDateTime);
        return dueDate == _selectedDate || (_selectedDate == _today && due < now && !item.IsCompleted);
    }

    private static bool IsPaused(TodoItem item) =>
        item.ReminderAt is null && item.CountdownPauseRemaining is { } remaining && remaining > TimeSpan.Zero;

    private static bool IsRunning(TodoItem item, DateTimeOffset now) =>
        item.ReminderState == ReminderState.Scheduled && item.ReminderAt is { } due && due > now;

    private void RenderTimer(DateTimeOffset now)
    {
        var candidates = _snapshot?.TodoItems.Where(item => item.Kind == TodoCreationKind.Countdown &&
            item.DeletedAt is null && !item.IsCompleted && (IsRunning(item, now) || IsPaused(item))).ToArray() ?? [];
        var item = candidates.FirstOrDefault(item => item.Id == _selectedTimerId)
            ?? candidates.MinBy(item => item.ReminderAt ?? DateTimeOffset.MaxValue);
        var changed = _focusedTimer?.Id != item?.Id;
        _focusedTimer = item;
        _selectedTimerId = item?.Id;
        if (!ReferenceEquals(TimerDelay.DataContext, item)) TimerDelay.DataContext = item;

        var paused = item is not null && IsPaused(item);
        TimerType.Text = item is null ? "暂无倒计时" : paused ? "倒计时已暂停" : "进行中的倒计时";
        TimerTitle.Text = item?.Title ?? string.Empty;
        TimerTitle.Visibility = item is null ? Visibility.Collapsed : Visibility.Visible;
        TimerActions.Visibility = item is null ? Visibility.Collapsed : Visibility.Visible;
        TimerPause.Content = paused ? "继续" : "暂停";
        AutomationProperties.SetName(TimerPause, paused ? "继续倒计时" : "暂停倒计时");
        UpdateTimerDisplay(now);
        if (changed && item is not null && IsVisible) UiMotion.SlideIn(TimerDigits, 4, 190);

        if (IsLoaded && IsVisible && item is not null && IsRunning(item, now))
        {
            _dateRefresh.Stop();
            _timer.Start();
        }
        else
        {
            _timer.Stop();
            ScheduleDateRefresh(now);
        }
    }

    private void Timer_Tick(object? sender, EventArgs e)
    {
        if (!IsLoaded || !IsVisible)
        {
            StopTimers();
            return;
        }

        var now = DateTimeOffset.Now;
        if (UpdateToday(now)) RefreshTimeline(now);
        if (_focusedTimer is null || !IsRunning(_focusedTimer, now))
        {
            RefreshTimeline(now);
            RenderTimer(now);
            return;
        }

        UpdateTimerDisplay(now);
    }

    private void UpdateTimerDisplay(DateTimeOffset now)
    {
        var item = _focusedTimer;
        var paused = item is not null && IsPaused(item);
        var remaining = paused ? item!.CountdownPauseRemaining!.Value : item?.ReminderAt is { } due ? due - now : TimeSpan.Zero;
        var seconds = (long)Math.Ceiling(Math.Max(0, remaining.TotalSeconds));
        TimerDigits.Text = seconds >= 3600 ? $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}"
            : $"{seconds / 60:00}:{seconds % 60:00}";
        TimerDigits.FontSize = TimerDigits.Text.Length > 8 ? 23 : TimerDigits.Text.Length > 5 ? 32 : 49;
        TimerCaption.Text = paused ? "已暂停" : item?.ReminderAt is { } deadline ? $"{deadline.LocalDateTime:HH:mm} 到期" : "当前没有活动计时";
        var duration = Math.Max(1, item?.CountdownDurationSeconds ?? TodoPlanner.DefaultCountdownDurationSeconds);
        UpdateRing(Math.Clamp(remaining.TotalSeconds / duration, 0, 1));
    }

    private void UpdateRing(double fraction)
    {
        if (fraction == _lastProgress) return;
        _lastProgress = fraction;
        const double center = 90;
        const double radius = 85.5;
        var start = new Point(center, center - radius);
        Geometry? geometry = null;
        if (fraction >= 1)
        {
            geometry = new EllipseGeometry(new Point(center, center), radius, radius);
        }
        else if (fraction > 0)
        {
            var angle = fraction * 2 * Math.PI;
            var end = new Point(center + radius * Math.Sin(angle), center - radius * Math.Cos(angle));
            var arc = new ArcSegment(end, new Size(radius, radius), 0, fraction > 0.5, SweepDirection.Clockwise, true);
            geometry = new PathGeometry([new PathFigure(start, [arc], false)]);
        }

        geometry?.Freeze();
        TimerProgress.Data = geometry;
    }

    private void UpdateNote()
    {
        _note = _snapshot?.Notes.Where(note => note.DeletedAt is null)
            .OrderByDescending(note => note.PinMode == PinMode.AlwaysOnTop)
            .ThenByDescending(note => note.ModifiedAt).ThenBy(note => note.Id).FirstOrDefault();
        var note = _note;
        NoteType.Text = note?.PinMode == PinMode.AlwaysOnTop ? "置顶便签" : "便签";
        NoteTitle.Text = note?.Title ?? "打开便签";
        if (note is not null && _preview is { } preview)
        {
            var key = (note.Id, note.RtfContent, preview);
            if (_notePreviewKey != key)
            {
                NotePreview.Text = preview(note);
                _notePreviewKey = key;
            }
        }
        else
        {
            _notePreviewKey = null;
            NotePreview.Text = string.Empty;
        }

        NotePreview.Visibility = string.IsNullOrWhiteSpace(NotePreview.Text) ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(NoteCard, note is null ? "打开便签列表" : $"打开便签，{note.Title}");
    }

    private void PageScroll_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var compact = e.NewSize.Width < 680;
        if (_compact == compact) return;
        _compact = compact;
        Workspace.Margin = compact ? new Thickness(14, 6, 14, 24) : new Thickness(24, 24, 24, 28);
        LayoutGap.Width = new GridLength(compact ? 0 : 26);
        SideColumn.MinWidth = compact ? 0 : 265;
        SideColumn.Width = compact ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        Grid.SetColumn(Side, compact ? 0 : 2);
        Grid.SetRow(Side, compact ? 1 : 0);
        Grid.SetRowSpan(Side, compact ? 1 : 2);
        Side.Margin = compact ? new Thickness(0, 6, 0, 0) : new Thickness(0);

        HeadingRow.Margin = compact ? new Thickness(0, 0, 0, 2) : new Thickness(0, 1, 0, 11);
        DayHeading.FontSize = compact ? 36 : 58;
        DayHeading.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        DayHeading.LineHeight = compact ? 42 : double.NaN;
        Counts.Margin = new Thickness(8, 0, 0, compact ? 5 : 10);
        DateNavigation.Margin = new Thickness(0, 0, 0, compact ? 4 : 12);
        DateStrip.Height = compact ? 40 : 56;
        foreach (var button in _dayButtons)
        {
            var number = (TextBlock)((StackPanel)button.Content).Children[1];
            number.FontSize = compact ? 16 : 19;
        }

        Grid.SetRow(Timeline, compact ? 2 : 1);
        Timeline.Margin = new Thickness(0, compact ? 7 : 20, 0, 0);
        TimelineHeading.Margin = new Thickness(0, 0, 0, compact ? 1 : 6);
        Resources["TodayEntryHeight"] = compact ? 50d : 70d;
        Resources["TodayEntryPadding"] = new Thickness(0, compact ? 0 : 6, 0, compact ? 0 : 6);

        TimerCard.Padding = compact ? new Thickness(12, 6, 14, 6) : new Thickness(20, 16, 20, 20);
        TimerCard.CornerRadius = new CornerRadius(compact ? 18 : 24);
        TimerDialColumn.Width = new GridLength(compact ? 112 : 0);
        ((Panel)TimerDial.Parent).Children.Remove(TimerDial);
        (compact ? CompactDial : WideDial).Children.Add(TimerDial);
        TimerDial.Width = TimerDial.Height = compact ? 100 : 184;
        TimerDial.Margin = compact ? new Thickness(0, 0, 12, 0) : new Thickness(0, 14, 0, 16);
        TimerHeading.Margin = new Thickness(0, 0, 0, compact ? 0 : 2);
        TimerTitle.FontSize = compact ? 16 : 19;
        TimerCaption.FontSize = compact ? 18 : 11;
        TimerActions.HorizontalAlignment = compact ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        TimerActions.Margin = compact ? new Thickness(0, 3, 0, 0) : new Thickness(0);
        TimerPause.MinHeight = TimerDelay.MinHeight = compact ? 32 : 38;

        var noteWasFocused = NoteCard.IsKeyboardFocusWithin;
        ((Panel)NoteCard.Parent).Children.Remove(NoteCard);
        (compact ? CompactNotes : Side).Children.Add(NoteCard);
        if (noteWasFocused) NoteCard.Focus();
    }

    private static TodoItem? ItemFrom(object? sender) =>
        sender is FrameworkElement element ? (element.DataContext as TimelineRow)?.Item ?? element.DataContext as TodoItem : null;

    private void TimelineSummary_Click(object sender, RoutedEventArgs e)
    {
        if (ItemFrom(sender) is not { } item) return;
        var now = DateTimeOffset.Now;
        if (item.Kind == TodoCreationKind.Countdown && !item.IsCompleted && (IsRunning(item, now) || IsPaused(item)))
        {
            _selectedTimerId = item.Id;
            RenderTimer(now);
            if (_compact == true) TimerCard.BringIntoView();
        }
        else EditTodoRequested?.Invoke(item);
    }

    private void TimelineEdit_Click(object sender, RoutedEventArgs e)
    {
        if (ItemFrom(sender) is { } item) EditTodoRequested?.Invoke(item);
    }

    private void TimelineAdd_Click(object sender, RoutedEventArgs e)
    {
        if (ItemFrom(sender) is { } item) AddChildRequested?.Invoke(item);
    }

    private void TimelineToggle_Click(object sender, RoutedEventArgs e)
    {
        if (ItemFrom(sender) is { } item) ToggleTodoRequested?.Invoke(item);
    }

    private void TimelineMore_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } button) return;
        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void Delay_Requested(object? sender, TodoQuickDelayEventArgs e)
    {
        if (ItemFrom(sender) is { } item) QuickDelayRequested?.Invoke(item, e);
    }

    private void TimerPause_Click(object sender, RoutedEventArgs e)
    {
        if (_focusedTimer is { } item) ToggleCountdownPauseRequested?.Invoke(item);
    }

    private void Note_Click(object sender, RoutedEventArgs e)
    {
        if (_note is { } note) OpenNoteRequested?.Invoke(note);
        else OpenNotesRequested?.Invoke();
    }

    private sealed class TimelineRow(TodoItem item) : INotifyPropertyChanged
    {
        private RowState _state;
        public TodoItem Item { get; private set; } = item;
        public string Title => _state.Title;
        public TodoCreationKind Kind => _state.Kind;
        public bool Completed => _state.Completed;
        public string Time => _state.Due is { } due ? due.LocalDateTime.ToString("HH:mm", CultureInfo.InvariantCulture) : "—";
        public string? ExactTime => _state.Due?.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        public string Glyph => Kind switch
        {
            TodoCreationKind.Countdown => "\uE916",
            TodoCreationKind.Alarm => "\uEA8F",
            _ => "\uE73E"
        };
        public Visibility ActionVisibility => Completed && Kind != TodoCreationKind.Todo ? Visibility.Collapsed : Visibility.Visible;
        public string CompletionLabel => $"{(Completed ? "重新打开" : "完成")}，{Title}";
        public string MenuLabel => $"更多操作，{Title}";
        public string AccessibleName => $"{Title}，{Metadata}{(ExactTime is { } time ? $"，{time}" : string.Empty)}";
        public string Metadata
        {
            get
            {
                var kind = Kind switch { TodoCreationKind.Countdown => "倒计时", TodoCreationKind.Alarm => "闹钟", _ => "待办" };
                var parent = _state.ParentTitle is { } title ? $" · 子待办，父项 {title}" : string.Empty;
                var status = _state.Paused ? " · 已暂停" : _state.Overdue ? $" · 已逾期 {_state.Due!.Value.LocalDateTime:yyyy-MM-dd}" : string.Empty;
                return $"{kind} · {_state.Group}{parent}{status}";
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public void Update(TodoItem current, string group, string? parentTitle, DateTimeOffset now)
        {
            var state = new RowState(current.Title, current.Kind, current.IsCompleted, current.ReminderAt,
                group, parentTitle, IsPaused(current), current.IsOverdue(now));
            Item = current;
            if (state == _state) return;
            _state = state;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }

        private readonly record struct RowState(string Title, TodoCreationKind Kind, bool Completed,
            DateTimeOffset? Due, string Group, string? ParentTitle, bool Paused, bool Overdue);
    }
}
