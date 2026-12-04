using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
using System.Windows.Threading;
using System.Windows.Input;
using System.Windows.Media;
using PinNote.Core.Models;
using PinNote.Core.Reminders;
using PinNote.Infrastructure;

namespace PinNote.Windows;

public sealed partial class TodoGroupWindow : Window
{
    private readonly TodoGroup _group;
    private readonly NoteSnapshot _snapshot;
    private readonly Func<bool> _materialEnabled;
    private readonly DispatcherTimer _countdownClock = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
    private List<TodoWindowRow> _rows = [];
    private List<TodoWindowRow> _runningCountdownRows = [];
    private TodoItem? _featuredCountdown;
    private ReminderLevel? _signalLevel;
    private readonly HashSet<Guid> _selectedIds = [];
    private readonly HashSet<Guid> _collapsedIds = [];
    private readonly Dictionary<Guid, int> _completionGenerations = [];
    private bool _initializing = true;
    private bool _allowClose;
    private bool _multiSelect;
    private Point _dragStart;
    private TodoWindowRow? _dragRow;
    private TodoWindowRow? _dropRow;
    private DropMode _dropMode;

    public TodoGroupWindow(TodoGroup group, NoteSnapshot snapshot, Func<bool> materialEnabled)
    {
        InitializeComponent();
        _group = group;
        _snapshot = snapshot;
        _materialEnabled = materialEnabled;
        CountdownDelayButton.Content = "时间";
        _countdownClock.Tick += CountdownClock_Tick;
        Loaded += (_, _) => UpdateCountdownVisibility();
        Unloaded += (_, _) => _countdownClock.Stop();
        IsVisibleChanged += (_, _) => UpdateCountdownVisibility();
        StateChanged += (_, _) => UpdateCountdownVisibility();
        Closed += (_, _) => _countdownClock.Stop();
        CreateTodoButton.KindSelected += kind => AddTodo(kind,
            string.IsNullOrWhiteSpace(NewTodoBox.Text) ? null : NewTodoBox.Text);
        if (Environment.GetEnvironmentVariable("PINNOTE_VISUAL_QA") == "1") ShowInTaskbar = true;
        Left = group.Left; Top = group.Top; Width = Math.Max(group.Width, MinWidth); Height = Math.Max(group.Height, MinHeight);
        _ = new SmallWindowWorkArea(this, 300, 240);
        ApplyPinMode();
        RefreshData();
        _initializing = false;
    }

    public TodoGroup Group => _group;
    public event Action<TodoGroupWindow>? Changed;
    public event Action<TodoGroupWindow>? GeometryChanged;
    public event Action<TodoGroupWindow>? HideRequested;
    public event Action<TodoGroupWindow>? OpenManagerRequested;
    public event Action<TodoGroupWindow>? NewGroupRequested;
    internal BackdropResult MaterialResult { get; private set; } = new(false, null, null);

    public void RefreshData()
    {
        if (GroupTitle.Text != _group.Name) GroupTitle.Text = _group.Name;
        var now = DateTimeOffset.Now;
        var items = _snapshot.TodoItems.Where(item => item.GroupId == _group.Id && item.DeletedAt is null).ToArray();
        var children = items.ToLookup(item => item.ParentId);
        _selectedIds.IntersectWith(items.Select(item => item.Id));
        _collapsedIds.IntersectWith(items.Select(item => item.Id));

        var existingRows = _rows.ToDictionary(row => row.Item.Id);
        var rows = new List<TodoWindowRow>(items.Length);
        var runningCountdownRows = new List<TodoWindowRow>();
        var pending = new Stack<(TodoItem Item, int Depth)>();
        PushChildren(null, 0);
        while (pending.TryPop(out var entry))
        {
            var item = entry.Item;
            if (!existingRows.TryGetValue(item.Id, out var row)) row = new TodoWindowRow(item);
            var collapsed = _collapsedIds.Contains(item.Id);
            row.Update(item, entry.Depth, children.Contains(item.Id), collapsed, _multiSelect, _selectedIds.Contains(item.Id), now);
            rows.Add(row);
            if (item.ReminderAt.HasValue && row.CountdownCardVisibility == Visibility.Visible)
                runningCountdownRows.Add(row);
            if (!collapsed) PushChildren(item.Id, entry.Depth + 1);
        }

        _runningCountdownRows = runningCountdownRows;
        if (!_rows.SequenceEqual(rows)) ReplaceVisibleRows(rows);
        EmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        var completed = items.Count(item => item.IsCompleted);
        var countSummary = items.Length == 0 ? "0 项待办" : $"{items.Length - completed} 项未完成 · {completed} 项已完成";
        var overdue = items.Where(item => item.IsOverdue(now)).Select(item => (ReminderLevel?)item.ReminderLevel).Max();
        var level = _signalLevel ?? overdue;
        ReminderSignalStripe.Visibility = level.HasValue ? Visibility.Visible : Visibility.Collapsed;
        ReminderSignalStripe.SetResourceReference(Border.BackgroundProperty, NoteWindow.ReminderBrushKey(level));
        StatusText.Text = level is { } reminderLevel ? $"已到期 · {TodoWindowRow.LevelLabel(reminderLevel)} · {countSummary}" : countSummary;
        RefreshCountdownCard(items, now);
        UpdateSelectionState();

        void PushChildren(Guid? parent, int depth)
        {
            foreach (var item in children[parent].OrderByDescending(item => item.SortOrder).ThenByDescending(item => item.Title))
                pending.Push((item, depth));
        }
    }

    private bool CanTickCountdown => IsLoaded && IsVisible && WindowState != WindowState.Minimized;

    private void UpdateCountdownVisibility()
    {
        if (CanTickCountdown) RefreshData();
        else _countdownClock.Stop();
    }

    private static bool IsActiveCountdown(TodoItem item, DateTimeOffset now) =>
        item.Kind == TodoCreationKind.Countdown && item.DeletedAt is null && !item.IsCompleted &&
        (item.ReminderAt is { } due
            ? item.ReminderState == ReminderState.Scheduled && due > now
            : item.CountdownPauseRemaining > TimeSpan.Zero);

    private void RefreshCountdownCard(IReadOnlyList<TodoItem> items, DateTimeOffset now, Guid? preferred = null)
    {
        var candidates = items.Where(item => IsActiveCountdown(item, now));
        var wanted = preferred ?? _featuredCountdown?.Id;
        var item = candidates.FirstOrDefault(item => item.Id == wanted)
            ?? candidates.MinBy(item => item.ReminderAt ?? DateTimeOffset.MaxValue);
        var focusInCard = CountdownCard.IsKeyboardFocusWithin;
        _featuredCountdown = item;
        if (!ReferenceEquals(CountdownDelayButton.DataContext, item)) CountdownDelayButton.DataContext = item;
        CountdownCard.Visibility = item is null ? Visibility.Collapsed : Visibility.Visible;
        if (item is null)
        {
            _countdownClock.Stop();
            if (focusInCard && IsActive) TodoList.Focus();
            return;
        }

        var paused = item.ReminderAt is null;
        CountdownTitle.Text = item.Title;
        CountdownStatus.Text = paused ? "倒计时已暂停" : "倒计时进行中";
        CountdownPauseButton.Content = paused ? "继续" : "暂停";
        AutomationProperties.SetName(CountdownPauseButton, paused ? "继续倒计时" : "暂停倒计时");
        UpdateCountdownDisplay(item, now);
        if (CanTickCountdown && (!paused || _runningCountdownRows.Count > 0)) _countdownClock.Start();
        else _countdownClock.Stop();
    }

    private void CountdownClock_Tick(object? sender, EventArgs e)
    {
        if (!CanTickCountdown)
        {
            _countdownClock.Stop();
            return;
        }

        var now = DateTimeOffset.Now;
        if (_featuredCountdown is not { } featured || !IsActiveCountdown(featured, now))
        {
            RefreshData();
            return;
        }

        if (featured.ReminderAt.HasValue) UpdateCountdownDisplay(featured, now);
        foreach (var row in _runningCountdownRows)
        {
            if (!IsActiveCountdown(row.Item, now))
            {
                RefreshData();
                return;
            }
            row.UpdateCountdownLabel(now);
        }
    }

    private void UpdateCountdownDisplay(TodoItem item, DateTimeOffset now)
    {
        var remaining = item.ReminderAt is { } due ? due - now : item.CountdownPauseRemaining.GetValueOrDefault();
        var digits = FormatCountdown(remaining);
        if (CountdownDigits.Text != digits)
        {
            CountdownDigits.Text = digits;
            CountdownDigits.FontSize = digits.Length <= 5 ? 29 : digits.Length <= 8 ? 22 : 14;
        }
        var duration = Math.Max(1, item.CountdownDurationSeconds ?? TodoPlanner.DefaultCountdownDurationSeconds);
        CountdownProgress.Value = Math.Clamp(remaining.TotalSeconds / duration, 0, 1);
    }

    private static string FormatCountdown(TimeSpan remaining)
    {
        var seconds = (long)Math.Ceiling(Math.Max(0, remaining.TotalSeconds));
        return seconds >= 3600 ? $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}"
            : $"{seconds / 60:00}:{seconds % 60:00}";
    }

    private void CountdownPause_Click(object sender, RoutedEventArgs e)
    {
        if (_featuredCountdown is not { } item || !_snapshot.TodoItems.Contains(item) ||
            !TodoPlanner.ToggleCountdownPause(item, DateTimeOffset.Now)) return;
        NotifyReminderChanged();
    }

    private void ContextShowCountdown_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: TodoWindowRow row }) return;
        var now = DateTimeOffset.Now;
        if (!IsActiveCountdown(row.Item, now)) return;
        RefreshCountdownCard(_snapshot.TodoItems.Where(item => item.GroupId == _group.Id).ToArray(), now, row.Item.Id);
        if (CountdownCard.IsVisible) CountdownPauseButton.Focus();
    }

    private void ReplaceVisibleRows(List<TodoWindowRow> rows)
    {
        var selected = TodoList.SelectedItem as TodoWindowRow;
        var focusedRow = RowFromSource(Keyboard.FocusedElement as DependencyObject);
        var keepFocus = TodoList.IsKeyboardFocusWithin;
        var scroll = FindVisualChild<ScrollViewer>(TodoList);
        var offset = scroll?.VerticalOffset ?? 0;
        var anchor = scroll is null ? null : FindVisualChild<VirtualizingStackPanel>(TodoList)?.Children
            .OfType<ListBoxItem>().FirstOrDefault(container =>
            {
                var top = container.TranslatePoint(new Point(0, 0), scroll).Y;
                return top + container.ActualHeight > 0 && top < scroll.ViewportHeight;
            })?.DataContext as TodoWindowRow;

        _rows = rows;
        TodoList.ItemsSource = _rows;
        TodoList.SelectedItem = selected is not null && rows.Contains(selected) ? selected : null;
        var focusTarget = focusedRow is not null && rows.Contains(focusedRow) ? focusedRow : TodoList.SelectedItem;
        Dispatcher.InvokeAsync(() =>
        {
            if (!ReferenceEquals(_rows, rows)) return;
            if (anchor is not null && rows.Contains(anchor)) TodoList.ScrollIntoView(anchor);
            else scroll?.ScrollToVerticalOffset(offset);

            if (!keepFocus || !(TodoList.IsKeyboardFocusWithin || Keyboard.FocusedElement is null)) return;
            if (focusTarget is not null && TodoList.ItemContainerGenerator.ContainerFromItem(focusTarget) is ListBoxItem container)
                container.Focus();
            else
                TodoList.Focus();
        }, DispatcherPriority.Loaded);
    }

    public void RefreshMaterial() => MaterialResult = NativeMethods.ApplyBackdrop(this, FrameBorder, _materialEnabled(), surfaceTintAlpha: 48);

    public void ShowFromTray(bool activate)
    {
        if (!IsVisible && !activate) { ShowActivated = false; Show(); ShowActivated = true; } else Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        if (activate) Activate();
    }

    public void CaptureGeometry()
    {
        if (WindowState != WindowState.Normal) return;
        _group.Left = Left; _group.Top = Top; _group.Width = Math.Max(Width, 360); _group.Height = Math.Max(Height, 300);
    }

    public void ApplyReminderSignal(ReminderLevel level)
    {
        if (_signalLevel == level) return;
        _signalLevel = level;
        RefreshData();
        if (level is ReminderLevel.Strong or ReminderLevel.Ultra) UiMotion.FadeIn(ReminderSignalStripe, 160);
    }

    public void RefreshReminderSignal()
    {
        var level = _snapshot.TodoItems
            .Where(item => item.GroupId == _group.Id && item.DeletedAt is null && !item.IsCompleted && item.ReminderState == ReminderState.Triggered)
            .Select(item => (ReminderLevel?)item.ReminderLevel)
            .Max();
        if (level == _signalLevel) RefreshData();
        else if (level is { } triggered) ApplyReminderSignal(triggered);
        else StopReminderSignal();
    }

    public void StopReminderSignal()
    {
        _signalLevel = null;
        ReminderSignalStripe.BeginAnimation(OpacityProperty, null);
        RefreshData();
    }

    public void AllowCloseAndClose() { _allowClose = true; Close(); }

    internal void EnableMultiSelectForVisualQa()
    {
        foreach (var row in _rows.Take(2)) _selectedIds.Add(row.Item.Id);
        SetMultiSelect(true);
    }

    internal ContextMenu OpenContextMenuForVisualQa()
    {
        UpdateLayout();
        var border = FindRowBorder(TodoList) ?? throw new InvalidOperationException("视觉测试未找到待办行。");
        var menu = border.ContextMenu ?? throw new InvalidOperationException("视觉测试未找到待办右键菜单。");
        menu.PlacementTarget = border;
        menu.IsOpen = true;
        return menu;
    }

    internal void ShowDropTargetForVisualQa()
    {
        if (_rows.Count > 1) SetDropState(_rows[1], DropMode.Child);
    }

    private static Border? FindRowBorder(DependencyObject parent)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is Border { Tag: TodoWindowRow }) return (Border)child;
            if (FindRowBorder(child) is { } found) return found;
        }
        return null;
    }
    private static T? FindVisualChild<T>(DependencyObject view) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(view); index++)
        {
            var child = VisualTreeHelper.GetChild(view, index);
            if (child is T match) return match;
            if (FindVisualChild<T>(child) is { } descendant) return descendant;
        }
        return null;
    }

    private async void Complete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: TodoWindowRow row } checkBox) return;
        var complete = checkBox.IsChecked == true;
        var generation = _completionGenerations.TryGetValue(row.Item.Id, out var previousGeneration)
            ? previousGeneration + 1
            : 1;
        _completionGenerations[row.Item.Id] = generation;
        TodoPlanner.SetCompleted(row.Item, complete, DateTimeOffset.Now);
        NotifyChanged();
        if (!complete) return;

        if (UiMotion.Enabled) await Task.Delay(160);
        if (!_completionGenerations.TryGetValue(row.Item.Id, out var currentGeneration)
            || currentGeneration != generation
            || !_snapshot.TodoItems.Contains(row.Item)
            || !row.Item.IsCompleted)
        {
            return;
        }
        var completedParents = TodoPlanner.CompleteEligibleAncestors(_snapshot.TodoItems, row.Item, DateTimeOffset.Now, parent =>
            _snapshot.Settings.AutoCompleteParentTodo || TodoDialogs.ConfirmParentCompletion(this, parent.Title));
        if (completedParents.Count == 0) return;
        NotifyChanged();
    }

    private void NewTodoBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        if (!string.IsNullOrWhiteSpace(NewTodoBox.Text)) AddTodo(TodoCreationKind.Todo, NewTodoBox.Text);
        e.Handled = true;
    }

    private void AddTodo(TodoCreationKind kind, string? title)
    {
        if (!TodoCreation.TryAdd(this, _snapshot, _group.Id, kind, NotifyChanged, title)) return;
        NewTodoBox.Clear();
        NotifyChanged();
    }

    private void GroupTitle_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_initializing) return;
        _group.Name = GroupTitle.Text;
        Changed?.Invoke(this);
    }

    private void TodoTitle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2 || ((FrameworkElement)sender).DataContext is not TodoWindowRow row) return;
        EditTodo(row);
        e.Handled = true;
    }

    private void AddChild_Click(object sender, RoutedEventArgs e) { if (((FrameworkElement)sender).DataContext is TodoWindowRow row) AddChild(row); }
    private void TodoQuickDelay_Requested(object? sender, TodoQuickDelayEventArgs e)
    {
        var item = (sender as FrameworkElement)?.DataContext switch
        {
            TodoWindowRow row => row.Item,
            TodoItem countdown => countdown,
            _ => null
        };
        if (item is not null) TodoQuickDelay.Apply(this, _snapshot, item, e, NotifyReminderChanged);
    }

    private void NotifyReminderChanged()
    {
        Changed?.Invoke(this);
        RefreshReminderSignal();
    }

    private void ContextAdd_Click(object sender, RoutedEventArgs e) { if (((FrameworkElement)sender).DataContext is TodoWindowRow row) AddChild(row); }
    private void AddChild(TodoWindowRow parent)
    {
        var title = TodoDialogs.PromptForTitle(this, "新增子待办"); if (title is null) return;
        _snapshot.TodoItems.Add(new TodoItem { GroupId = _group.Id, ParentId = parent.Item.Id, Title = title, SortOrder = _snapshot.TodoItems.Count(item => item.ParentId == parent.Item.Id) });
        _collapsedIds.Remove(parent.Item.Id); NotifyChanged();
    }

    private void ContextEdit_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is TodoWindowRow row) EditTodo(row);
    }

    private void EditTodo(TodoWindowRow row)
    {
        var title = TodoDialogs.PromptForTitle(this, "编辑待办", row.Item.Title);
        if (title is null) return;
        row.Item.Title = title;
        NotifyChanged();
    }

    private void ContextReminder_Click(object sender, RoutedEventArgs e) { if (((FrameworkElement)sender).DataContext is TodoWindowRow row) SetReminder(row); }
    private void ContextDuplicate_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not TodoWindowRow row) return;
        ItemLifecycle.DuplicateTodoTree(_snapshot.TodoItems, row.Item);
        NotifyChanged();
    }
    private void SetReminder(TodoWindowRow row)
    {
        if (TodoCreation.EditReminder(this, _snapshot.Settings, row.Item, NotifyChanged)) NotifyChanged();
    }

    private void ContextDelete_Click(object sender, RoutedEventArgs e) { if (((FrameworkElement)sender).DataContext is TodoWindowRow row) Delete(row); }
    private void Delete(TodoWindowRow row)
    {
        var descendants = TodoPlanner.Descendants(_snapshot.TodoItems, row.Item.Id);
        var suffix = descendants.Count == 0 ? string.Empty : $"及其 {descendants.Count} 项子待办";
        if (!TodoDialogs.Confirm(this, "删除待办", $"确定将“{row.Item.Title}”{suffix}移入回收站吗？之后可以恢复。", true)) return;
        var ids = ItemLifecycle.MoveTodoTreeToTrash(_snapshot.TodoItems, row.Item, DateTimeOffset.Now);
        _selectedIds.ExceptWith(ids); NotifyChanged();
    }

    private void MultiSelect_Click(object sender, RoutedEventArgs e) => SetMultiSelect(!_multiSelect);
    private void CancelMultiSelect_Click(object sender, RoutedEventArgs e) => SetMultiSelect(false);
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.System && e.SystemKey == Key.Space)
        {
            SystemCommands.ShowSystemMenu(this, DragGrip.PointToScreen(new Point(0, DragGrip.ActualHeight)));
            e.Handled = true;
            return;
        }

        if (e.Key != Key.Escape) return;
        if (CreateTodoButton.TryCloseMenu()) e.Handled = true;
        else if (_multiSelect)
        {
            SetMultiSelect(false);
            MoreButton.Focus();
            e.Handled = true;
        }
    }
    private void ContextMultiSelect_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not TodoWindowRow row) return;
        _selectedIds.Add(row.Item.Id);
        SetMultiSelect(true);
    }
    private void SetMultiSelect(bool enabled)
    {
        _multiSelect = enabled; if (!enabled) _selectedIds.Clear();
        BatchBar.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        MultiSelectMenuItem.Header = enabled ? "结束多选" : "多选";
        RefreshData();
    }
    private void Selection_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: TodoWindowRow row } box) return;
        if (box.IsChecked == true) _selectedIds.Add(row.Item.Id); else _selectedIds.Remove(row.Item.Id);
        row.IsSelected = box.IsChecked == true; UpdateSelectionState();
    }
    private void BatchReminder_Click(object sender, RoutedEventArgs e)
    {
        var items = SelectedItems(); if (items.Count == 0) return;
        var selection = TodoDialogs.PromptForReminder(this, $"为 {items.Count} 项待办统一设置提醒", items[0].ReminderAt, items[0].ReminderLevel, false);
        if (selection?.Due is not { } due) return;
        foreach (var item in items) TodoPlanner.Schedule(item, due, selection.Value.Level); NotifyChanged();
    }
    private void BatchDelete_Click(object sender, RoutedEventArgs e)
    {
        var items = SelectedItems();
        if (items.Count == 0) return;

        var children = _snapshot.TodoItems.Where(item => item.DeletedAt is null).ToLookup(item => item.ParentId);
        var affected = new HashSet<Guid>();
        var pending = new Stack<TodoItem>(items);
        while (pending.TryPop(out var item))
        {
            if (!affected.Add(item.Id)) continue;
            foreach (var child in children[item.Id]) pending.Push(child);
        }

        if (!TodoDialogs.Confirm(this, "批量删除待办", $"确定将选中的待办及其子待办，共 {affected.Count} 项移入回收站吗？", true)) return;
        var now = DateTimeOffset.Now;
        foreach (var item in items.Where(item => item.ParentId is not { } parent || !affected.Contains(parent)))
            ItemLifecycle.MoveTodoTreeToTrash(_snapshot.TodoItems, item, now);
        _selectedIds.Clear();
        NotifyChanged();
    }
    private List<TodoItem> SelectedItems() => _snapshot.TodoItems.Where(item => item.DeletedAt is null && _selectedIds.Contains(item.Id)).ToList();
    private void UpdateSelectionState()
    {
        SelectionText.Text = $"已选 {_selectedIds.Count} 项"; BatchReminderButton.IsEnabled = BatchDeleteButton.IsEnabled = _selectedIds.Count > 0;
    }

    private void ToggleExpanded_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not TodoWindowRow row) return;
        if (!_collapsedIds.Add(row.Item.Id)) _collapsedIds.Remove(row.Item.Id); RefreshData();
    }

    private void TodoList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(TodoList);
        var source = e.OriginalSource as DependencyObject;
        for (var element = source; element is not null && element is not ListBoxItem; element = GetInputParent(element))
        {
            if (element is ButtonBase)
            {
                _dragRow = null;
                return;
            }
        }
        _dragRow = RowFromSource(source);
    }
    private void TodoList_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragRow is null) return;
        var point = e.GetPosition(TodoList);
        if (Math.Abs(point.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(point.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        DragDrop.DoDragDrop(TodoList, _dragRow.Item.Id.ToString(), DragDropEffects.Move); _dragRow = null; ClearDropState();
    }
    private void TodoList_DragOver(object sender, DragEventArgs e)
    {
        var row = RowFromSource(e.OriginalSource as DependencyObject);
        if (row is null || !Guid.TryParse(e.Data.GetData(DataFormats.StringFormat) as string, out var draggedId) || draggedId == row.Item.Id) { e.Effects = DragDropEffects.None; ClearDropState(); return; }
        var container = TodoList.ItemContainerGenerator.ContainerFromItem(row) as ListBoxItem;
        if (container is null) return;
        var y = e.GetPosition(container).Y; var ratio = y / Math.Max(1, container.ActualHeight);
        var mode = ratio < .25 ? DropMode.Before : ratio > .75 ? DropMode.After : DropMode.Child;
        SetDropState(row, mode); e.Effects = DragDropEffects.Move; e.Handled = true;
    }
    private void TodoList_Drop(object sender, DragEventArgs e)
    {
        if (_dropRow is null || !Guid.TryParse(e.Data.GetData(DataFormats.StringFormat) as string, out var id) || _snapshot.TodoItems.FirstOrDefault(item => item.Id == id) is not { } dragged) { ClearDropState(); return; }
        MoveTodo(dragged, _dropRow.Item, _dropMode);
        ClearDropState(); e.Handled = true;
    }
    private void TodoList_DragLeave(object sender, DragEventArgs e) { if (!TodoList.IsMouseOver) ClearDropState(); }
    private void SetDropState(TodoWindowRow row, DropMode mode)
    {
        if (_dropRow == row && _dropMode == mode) return; ClearDropState(); _dropRow = row; _dropMode = mode; row.SetDrop(mode);
    }
    private void ClearDropState() { _dropRow?.SetDrop(DropMode.None); _dropRow = null; _dropMode = DropMode.None; }
    private TodoWindowRow? RowFromSource(DependencyObject? source)
    {
        while (source is not null && source is not ListBoxItem) source = GetInputParent(source);
        return (source as ListBoxItem)?.DataContext as TodoWindowRow;
    }

    private static DependencyObject? GetInputParent(DependencyObject source) =>
        source is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(source) : LogicalTreeHelper.GetParent(source);

    private void TodoList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is not ListBoxItem { DataContext: TodoWindowRow row } container) return;
        if (e.Key == Key.Enter)
        {
            EditTodo(row);
            e.Handled = true;
        }
        else if (e.Key == Key.Apps || e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift)
        {
            OpenRowMenu(container);
            e.Handled = true;
        }
    }

    private void RowMore_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement button && RowFromSource(button) is { } row &&
            TodoList.ItemContainerGenerator.ContainerFromItem(row) is ListBoxItem container)
            OpenRowMenu(container);
    }

    private static void OpenRowMenu(ListBoxItem container)
    {
        if (FindRowBorder(container) is not { ContextMenu: { } menu } border) return;
        menu.PlacementTarget = border;
        menu.Placement = PlacementMode.Bottom;
        menu.Closed += RestoreRowMenuPlacement;
        menu.IsOpen = true;
    }

    private static void RestoreRowMenuPlacement(object sender, RoutedEventArgs e)
    {
        var menu = (ContextMenu)sender;
        menu.Closed -= RestoreRowMenuPlacement;
        menu.ClearValue(ContextMenu.PlacementProperty);
    }

    private void More_Click(object sender, RoutedEventArgs e)
    {
        var menu = MoreButton.ContextMenu;
        menu.PlacementTarget = MoreButton;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void ContextMove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: TodoWindowRow row }) return;
        var excluded = TodoPlanner.Descendants(_snapshot.TodoItems, row.Item.Id).Select(item => item.Id).ToHashSet();
        excluded.Add(row.Item.Id);
        var targets = _snapshot.TodoItems
            .Where(item => item.GroupId == _group.Id && item.DeletedAt is null && !excluded.Contains(item.Id))
            .OrderBy(item => item.Title).ToArray();
        if (targets.Length == 0)
        {
            MessageBox.Show(this, "分组内没有可用的目标待办。", "移动待办");
            return;
        }

        var dialog = new Window
        {
            Owner = this, Title = "移动待办", Width = 360, Height = 320,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false
        };
        var panel = new Grid { Margin = new Thickness(12) };
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new RowDefinition());
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panel.Children.Add(new TextBlock { Text = "选择目标待办与放置位置", Margin = new Thickness(0, 0, 0, 8) });
        var list = new ListBox { ItemsSource = targets, DisplayMemberPath = nameof(TodoItem.Title), SelectedIndex = 0 };
        AutomationProperties.SetName(list, "目标待办");
        Grid.SetRow(list, 1);
        panel.Children.Add(list);
        var actions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
        Grid.SetRow(actions, 2);
        panel.Children.Add(actions);
        var mode = DropMode.None;
        foreach (var (placement, label) in new[] { (DropMode.Before, "之前"), (DropMode.After, "之后"), (DropMode.Child, "设为子项") })
        {
            var button = new Button { Content = label, MinHeight = 32, Margin = new Thickness(4, 0, 0, 0) };
            button.SetResourceReference(StyleProperty, "SecondaryButtonStyle");
            button.Click += (_, _) => { if (list.SelectedItem is TodoItem) { mode = placement; dialog.DialogResult = true; } };
            actions.Children.Add(button);
        }

        var cancel = new Button { Content = "取消", IsCancel = true, MinHeight = 32, Margin = new Thickness(4, 0, 0, 0) };
        cancel.SetResourceReference(StyleProperty, "QuietButtonStyle");
        actions.Children.Add(cancel);
        dialog.Content = panel;
        dialog.Loaded += (_, _) => list.Focus();
        if (dialog.ShowDialog() == true && list.SelectedItem is TodoItem target) MoveTodo(row.Item, target, mode);
    }

    private void MoveTodo(TodoItem item, TodoItem target, DropMode mode)
    {
        if (!TodoPlanner.Move(_snapshot.TodoItems, item, target, mode == DropMode.Child, mode == DropMode.After)) return;
        if (mode == DropMode.Child) _collapsedIds.Remove(target.Id);
        NotifyChanged();
    }

    private void NotifyChanged() { Changed?.Invoke(this); RefreshData(); }
    private void NewGroup_Click(object sender, RoutedEventArgs e) => NewGroupRequested?.Invoke(this);
    private void PinButton_Click(object sender, RoutedEventArgs e) { _group.PinMode = _group.PinMode == PinMode.Desktop ? PinMode.AlwaysOnTop : PinMode.Desktop; ApplyPinMode(); Changed?.Invoke(this); }
    private void ApplyPinMode()
    {
        Topmost = _group.PinMode == PinMode.AlwaysOnTop;
        PinButton.SetResourceReference(Control.ForegroundProperty, Topmost ? "PrimaryBrush" : "TextSecondaryBrush");
        PinButton.ToolTip = Topmost ? "已全局置顶，点击切换到桌面模式" : "桌面模式，点击全局置顶";
        AutomationProperties.SetItemStatus(PinButton, Topmost ? "全局置顶" : "桌面模式");
    }
    private void Hide_Click(object sender, RoutedEventArgs e) => HideRequested?.Invoke(this);
    private void OpenManager_Click(object sender, RoutedEventArgs e) => OpenManagerRequested?.Invoke(this);
    private void DragGrip_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        e.Handled = true;
        DragMove();
    }

    private void DragGrip_MouseRightButtonUp(object sender, MouseButtonEventArgs e) =>
        SystemCommands.ShowSystemMenu(this, PointToScreen(e.GetPosition(this)));

    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        RefreshMaterial();
        NativeMethods.InstallMessageHook(
            this,
            () => ((App)Application.Current).ShowManager(),
            () => ((App)Application.Current).RefreshRemindersForSystemChange());
    }
    private void Window_Closing(object? sender, CancelEventArgs e) { if (_allowClose) return; e.Cancel = true; HideRequested?.Invoke(this); }
    private void Window_GeometryChanged(object? sender, EventArgs e) { if (_initializing || WindowState != WindowState.Normal) return; CaptureGeometry(); GeometryChanged?.Invoke(this); }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.HeightChanged)
        {
            var compact = e.NewSize.Height < 340;
            var shortWindow = e.NewSize.Height < 270;
            GroupHeading.Margin = shortWindow ? new Thickness(8, 2, 8, 2)
                : compact ? new Thickness(8, 3, 8, 5) : new Thickness(8, 6, 8, 9);
            CountdownCard.Padding = compact ? new Thickness(10, 4, 10, 4) : new Thickness(12, 9, 12, 9);
            CountdownCard.Margin = new Thickness(10, 0, 10, shortWindow ? 4 : 8);
            CountdownProgress.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            BatchBar.Margin = new Thickness(10, 0, 10, shortWindow ? 2 : 4);
            BatchBar.Padding = new Thickness(8, shortWindow ? 0 : 3, 8, shortWindow ? 0 : 3);
            QuickEntrySurface.Margin = new Thickness(10, shortWindow ? 3 : 8, 10, shortWindow ? 3 : 8);
            QuickEntrySurface.Padding = new Thickness(shortWindow ? 2 : 4);
        }
        Window_GeometryChanged(sender, e);
    }

    private enum DropMode { None, Before, Child, After }

    private sealed class TodoWindowRow(TodoItem item) : INotifyPropertyChanged
    {
        private bool _isSelected;
        private RowState _state;
        private DropMode _dropMode;

        public TodoItem Item { get; private set; } = item;
        public string Title => _state.Title;
        public bool IsCompleted => _state.Completed;
        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value) return;
                _isSelected = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(SelectedMarker));
            }
        }

        public string AccessibleName => _state.Depth == 0 ? Title : $"{Title}，层级 {_state.Depth + 1}";
        public Thickness Indent => new(Math.Min(_state.Depth, 3) * 16, 0, 0, 0);
        public Visibility SelectionVisibility => _state.MultiSelect ? Visibility.Visible : Visibility.Collapsed;
        public Visibility SelectedMarker => IsSelected ? Visibility.Visible : Visibility.Collapsed;
        public Visibility ExpandVisibility => _state.HasChildren ? Visibility.Visible : Visibility.Hidden;
        public string ExpandGlyph => _state.Collapsed ? "\uE76C" : "\uE70D";
        public string ExpandLabel => _state.Collapsed ? "展开子待办" : "折叠子待办";
        public string CompleteLabel => IsCompleted ? "恢复为未完成" : "标记完成";
        public TextDecorationCollection? Strike => IsCompleted ? TextDecorations.Strikethrough : null;
        public Visibility CountdownCardVisibility => _state.ActiveCountdown ? Visibility.Visible : Visibility.Collapsed;
        public string CountdownLabel { get; private set; } = string.Empty;
        public Visibility ReminderVisibility => _state.ReminderAt.HasValue || _state.PauseRemaining.HasValue ? Visibility.Visible : Visibility.Collapsed;
        public string ReminderText => _state.PauseRemaining is { } remaining ? $"已暂停 · 剩余 {FormatCountdown(remaining)}"
            : _state.ReminderAt is not { } due ? string.Empty
            : $"{(_state.Overdue ? "已到期 · " : string.Empty)}{due.LocalDateTime:MM-dd HH:mm:ss} · {LevelLabel(_state.Level)}";
        public Brush ReminderBrush => Resource(_state.Overdue ? NoteWindow.ReminderBrushKey(_state.Level) : "TextSecondaryBrush");
        public Brush DropBackground => _dropMode == DropMode.Child ? Resource("SelectedBrush") : Brushes.Transparent;
        public Brush DropBorder => _dropMode == DropMode.None ? Brushes.Transparent : Resource("PrimaryBrush");
        public Thickness DropThickness => _dropMode switch
        {
            DropMode.Before => new Thickness(0, 2, 0, 0),
            DropMode.After => new Thickness(0, 0, 0, 2),
            DropMode.Child => new Thickness(1),
            _ => new Thickness(0)
        };

        public event PropertyChangedEventHandler? PropertyChanged;

        public void Update(TodoItem current, int depth, bool hasChildren, bool collapsed, bool multiSelect, bool selected, DateTimeOffset now)
        {
            var state = new RowState(current.Title, depth, hasChildren, collapsed, multiSelect, current.IsCompleted,
                current.ReminderAt, current.ReminderLevel, current.Kind, current.IsOverdue(now), current.CountdownPauseRemaining,
                IsActiveCountdown(current, now));
            if (!ReferenceEquals(Item, current) || _state != state)
            {
                Item = current;
                _state = state;
                OnPropertyChanged(string.Empty);
            }
            IsSelected = selected;
            UpdateCountdownLabel(now);
        }

        public void UpdateCountdownLabel(DateTimeOffset now)
        {
            var label = string.Empty;
            if (_state.ActiveCountdown)
            {
                var remaining = Item.ReminderAt is { } due ? due - now : Item.CountdownPauseRemaining.GetValueOrDefault();
                label = FormatCountdownLabel(remaining);
            }
            if (CountdownLabel == label) return;
            CountdownLabel = label;
            OnPropertyChanged(nameof(CountdownLabel));
        }

        private static string FormatCountdownLabel(TimeSpan remaining)
        {
            if (remaining.TotalHours >= 1)
                return $"{Math.Floor(remaining.TotalHours * 10) / 10:0.0}时";
            if (remaining.TotalMinutes >= 1)
                return $"{(long)remaining.TotalMinutes}分";
            return $"{Math.Max(1, (long)remaining.TotalSeconds)}秒";
        }

        public void SetDrop(DropMode mode)
        {
            if (_dropMode == mode) return;
            _dropMode = mode;
            OnPropertyChanged(nameof(DropBackground));
            OnPropertyChanged(nameof(DropBorder));
            OnPropertyChanged(nameof(DropThickness));
        }

        private void OnPropertyChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        private static Brush Resource(string key) => (Brush)Application.Current.FindResource(key);

        public static string LevelLabel(ReminderLevel level) => level switch
        {
            ReminderLevel.Weak => "弱提醒",
            ReminderLevel.Normal => "普通提醒",
            ReminderLevel.Strong => "强提醒",
            ReminderLevel.Ultra => "超强提醒",
            _ => "提醒"
        };

        private readonly record struct RowState(string Title, int Depth, bool HasChildren, bool Collapsed,
            bool MultiSelect, bool Completed, DateTimeOffset? ReminderAt, ReminderLevel Level, TodoCreationKind Kind, bool Overdue,
            TimeSpan? PauseRemaining, bool ActiveCountdown);
    }
}
