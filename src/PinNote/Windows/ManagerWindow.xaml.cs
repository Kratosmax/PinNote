using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using PinNote.Core.Models;
using PinNote.Core.Reminders;
using PinNote.Infrastructure;

namespace PinNote.Windows;

public sealed partial class ManagerWindow : Window
{
    private readonly NoteSnapshot _snapshot;
    private readonly Func<NoteDocument> _createNote;
    private readonly Action<NoteDocument> _openNote;
    private readonly Action<NoteDocument, bool> _setVisibility;
    private readonly Action<NoteDocument> _deleteNote;
    private readonly Func<NoteDocument, NoteDocument> _duplicateNote;
    private readonly Action<NoteDocument> _restoreNote;
    private readonly Action<NoteDocument> _purgeNote;
    private readonly Action<TodoGroup, bool> _setTodoGroupVisibility;
    private readonly Action _changed;
    private readonly Func<SettingsPanel> _createSettingsPanel;
    private readonly ResettableRows<NoteRow> _noteRows = [];
    private readonly ResettableRows<TodoRow> _todoRows = [];
    private readonly ResettableRows<OverviewRow> _overviewRows = [];
    private readonly ResettableRows<GroupFilter> _groups = [];
    private readonly ResettableRows<GroupChoice> _groupChoices = [];
    private readonly Dictionary<Guid, (string Rtf, string Plain)> _noteText = [];
    private readonly DispatcherTimer _searchTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private GroupFilter? _lastNoteGroup;
    private GroupFilter? _lastTodoGroup;
    private bool _updatingGroupList;
    private bool _updatingSearchScope;
    private bool _refreshingNoteBatch;

    public static readonly DependencyProperty IsCompactLayoutProperty = DependencyProperty.Register(
        nameof(IsCompactLayout), typeof(bool), typeof(ManagerWindow), new PropertyMetadata(false));

    public bool IsCompactLayout => (bool)GetValue(IsCompactLayoutProperty);
    private readonly HashSet<Guid> _selectedNotes = [];
    private readonly HashSet<Guid> _selectedTodos = [];
    private readonly Dictionary<Guid, long> _completionGenerations = [];
    private long _nextCompletionGeneration;
    private bool _todayMode = true;
    private int _workspaceIndex;
    private bool _todoMode;
    private OverviewMode _overviewMode;
    private bool _noteMultiSelect;
    private bool _todoMultiSelect;
    private bool _updatingSelectAll;
    private bool _allowClose;

    public ManagerWindow(NoteSnapshot snapshot, Func<NoteDocument> createNote, Action<NoteDocument> openNote,
        Action<NoteDocument, bool> setVisibility, Action<NoteDocument> deleteNote,
        Func<NoteDocument, NoteDocument> duplicateNote, Action<NoteDocument> restoreNote, Action<NoteDocument> purgeNote,
        Action<TodoGroup, bool> setTodoGroupVisibility, Action changed, Func<SettingsPanel> createSettingsPanel)
    {
        InitializeComponent();
        _snapshot = snapshot;
        _createNote = createNote;
        _openNote = openNote;
        _setVisibility = setVisibility;
        _deleteNote = deleteNote;
        _duplicateNote = duplicateNote;
        _restoreNote = restoreNote;
        _purgeNote = note =>
        {
            purgeNote(note);
            _noteText.Remove(note.Id);
        };
        _setTodoGroupVisibility = setTodoGroupVisibility;
        _changed = changed;
        _createSettingsPanel = createSettingsPanel;
        CreateTodoButton.KindSelected += CreateTodoInSelectedGroup;
        TodayCreateButton.KindSelected += CreateTodayTodo;
        TodayView.EditTodoRequested += EditTodoReminder;
        TodayView.ToggleTodoRequested += ToggleTodayTodo;
        TodayView.AddChildRequested += AddChildTodo;
        TodayView.OpenNoteRequested += _openNote;
        TodayView.QuickDelayRequested += ApplyTodoQuickDelay;
        TodayView.ToggleCountdownPauseRequested += ToggleCountdownPause;
        TodayView.OpenNotesRequested += ShowNoteMode;
        DataContext = this;
        _searchTimer.Tick += (_, _) => ApplySearch();
        GroupList.ItemsSource = _groups;
        NoteList.ItemsSource = _noteRows;
        TodoList.ItemsSource = _todoRows;
        OverviewList.ItemsSource = _overviewRows;
        SearchFilterCombo.ItemsSource = new[]
        {
            new SearchFilterOption(SearchFilter.CurrentView, "当前视图"),
            new SearchFilterOption(SearchFilter.All, "全部"),
            new SearchFilterOption(SearchFilter.Notes, "便签"),
            new SearchFilterOption(SearchFilter.Todos, "待办"),
            new SearchFilterOption(SearchFilter.WithReminder, "有提醒"),
            new SearchFilterOption(SearchFilter.Overdue, "已逾期"),
            new SearchFilterOption(SearchFilter.CompletedTodos, "已完成待办"),
            new SearchFilterOption(SearchFilter.IncompleteTodos, "未完成待办")
        };
        SearchFilterCombo.SelectedIndex = 0;
        BatchGroupCombo.ItemsSource = _groupChoices;
        RefreshAll();
    }

    public IReadOnlyList<GroupChoice> GroupChoices => _groupChoices;

    public static readonly DependencyProperty NoteSelectionVisibilityProperty = DependencyProperty.Register(
        nameof(NoteSelectionVisibility), typeof(Visibility), typeof(ManagerWindow), new PropertyMetadata(Visibility.Collapsed));

    public static readonly DependencyProperty TodoSelectionVisibilityProperty = DependencyProperty.Register(
        nameof(TodoSelectionVisibility), typeof(Visibility), typeof(ManagerWindow), new PropertyMetadata(Visibility.Collapsed));

    public Visibility NoteSelectionVisibility => (Visibility)GetValue(NoteSelectionVisibilityProperty);

    public Visibility TodoSelectionVisibility => (Visibility)GetValue(TodoSelectionVisibilityProperty);

    public void AllowCloseAndClose()
    {
        _allowClose = true;
        Close();
    }

    internal void SelectNotesForVisualQa()
    {
        ShowNoteMode();
        SetNoteMultiSelect(true);
        foreach (var row in _noteRows.Take(2))
        {
            row.IsSelected = true;
            _selectedNotes.Add(row.Note.Id);
        }
        UpdateNoteBatchState();
    }

    internal void ShowTodayModeForVisualQa() => ShowTodayMode();
    internal void ShowTodoModeForVisualQa() => SwitchMode(todoMode: true);
    public void ShowNoteMode() => SwitchMode(todoMode: false);
    public void ShowTodoMode() => SwitchMode(todoMode: true);
    public void CreateTodo()
    {
        if (_todayMode)
        {
            CreateTodayTodo(TodoCreationKind.Todo);
            return;
        }
        SwitchMode(todoMode: true);
        CreateTodoInSelectedGroup(TodoCreationKind.Todo);
    }

    internal void SelectTodosForVisualQa()
    {
        SetTodoMultiSelect(true);
        foreach (var row in _todoRows.Take(2))
        {
            row.IsSelected = true;
            _selectedTodos.Add(row.Item.Id);
        }
        UpdateTodoBatchState();
    }

    internal void OpenReminderDialogForVisualQa() =>
        TryPromptForReminder("视觉测试：待办提醒", DateTimeOffset.Now.AddHours(1), ReminderLevel.Strong,
            true, out _, out _);

    internal void ShowUnifiedSearchForVisualQa()
    {
        SearchBox.Text = string.Empty;
        SearchFilterCombo.SelectedIndex = 1;
        if (_overviewMode != OverviewMode.UnifiedSearch) ShowOverview(OverviewMode.UnifiedSearch);
    }

    internal void ShowReminderCenterForVisualQa()
    {
        SearchBox.Text = string.Empty;
        ShowOverview(OverviewMode.ReminderCenter);
    }

    internal void ShowRecycleBinForVisualQa()
    {
        SearchBox.Text = string.Empty;
        ShowOverview(OverviewMode.RecycleBin);
    }

    public void ShowSettingsMode() => SettingsMode_Click(this, new RoutedEventArgs());
    private void SettingsMode_Click(object sender, RoutedEventArgs e)
    {
        _searchTimer.Stop();
        SetWorkspaceSelection(3);
        if (SettingsPanelControl.Visibility == Visibility.Visible) return;
        var returnToToday = _todayMode;
        SetTodayLayout(false);
        _overviewMode = OverviewMode.None;
        SidebarTitle.Text = "设置分类";
        NotePanel.Visibility = Visibility.Collapsed; TodoPanel.Visibility = Visibility.Collapsed;
        OverviewPanel.Visibility = Visibility.Collapsed; SettingsPanelControl.Visibility = Visibility.Visible;
        GroupList.Visibility = Visibility.Collapsed; SettingsNavPanel.Visibility = Visibility.Visible;
        OverviewNavPanel.Visibility = Visibility.Collapsed; AddGroupButton.Visibility = Visibility.Collapsed;
        SearchBox.Visibility = Visibility.Collapsed; SearchFilterCombo.Visibility = Visibility.Collapsed;
        TodoWindowButton.Visibility = Visibility.Collapsed; CreateItemButton.Visibility = Visibility.Collapsed;
        SearchToolbar.Visibility = Visibility.Collapsed;
        GroupActions.Visibility = Visibility.Collapsed;
        PageTitle.Text = "设置";
        var panel = _createSettingsPanel();
        panel.CancelRequested += (_, _) =>
        {
            if (returnToToday) ShowTodayMode();
            else ShowNoteMode();
        };
        SettingsPanelControl.Content = panel;
        UiMotion.FadeIn(SettingsPanelControl);
    }
    private void SettingsNavAppearance_Click(object sender, RoutedEventArgs e) => ScrollSettings("appearance");
    private void SettingsNavGeneral_Click(object sender, RoutedEventArgs e) => ScrollSettings("general");
    private void SettingsNavShortcuts_Click(object sender, RoutedEventArgs e) => ScrollSettings("shortcuts");
    private void SettingsNavNetwork_Click(object sender, RoutedEventArgs e) => ScrollSettings("network");
    private void SettingsNavUpdates_Click(object sender, RoutedEventArgs e) => ScrollSettings("updates");
    private void ScrollSettings(string section)
    {
        if (SettingsPanelControl.Content is SettingsPanel panel)
        {
            panel.ScrollToSection(section);
        }
    }
    private void Window_SourceInitialized(object? sender, EventArgs e) =>
        NativeMethods.InstallMessageHook(this, () => ((App)Application.Current).ShowManager(),
            () => ((App)Application.Current).RefreshRemindersForSystemChange());

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_allowClose) return;
        e.Cancel = true;
        Hide();
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged) return;
        UpdateWorkspaceLayout(e.NewSize.Width);
    }

    private void UpdateWorkspaceLayout(double width)
    {
        var narrow = width < 760;
        var compact = width < 960;
        SetValue(IsCompactLayoutProperty, compact);
        var showSidebar = !_todayMode && !narrow;
        Sidebar.Visibility = showSidebar ? Visibility.Visible : Visibility.Collapsed;
        SidebarColumn.Width = new GridLength(showSidebar ? compact ? 168 : 200 : 0);
        WorkspaceBrand.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        var inset = narrow ? 12 : compact ? 16 : 24;
        MainContent.Margin = new Thickness(inset, 16, inset, 12);
    }

    private void SetTodayLayout(bool today)
    {
        if (!today) TodayCreateButton.TryCloseMenu();
        _todayMode = today;
        TodayView.Visibility = today ? Visibility.Visible : Visibility.Collapsed;
        TodayCreateButton.Visibility = today ? Visibility.Visible : Visibility.Hidden;
        PageHeading.Visibility = today ? Visibility.Collapsed : Visibility.Visible;
        UpdateWorkspaceLayout(ManagerLayout.ActualWidth > 0 ? ManagerLayout.ActualWidth : Width);
    }

    private void SetWorkspaceSelection(int index)
    {
        var changed = _workspaceIndex != index;
        _workspaceIndex = index;
        TodayModeButton.IsChecked = index == 0;
        NoteModeButton.IsChecked = index == 1;
        TodoModeButton.IsChecked = index == 2;
        SettingsModeButton.IsChecked = index == 3;
        var selected = index switch
        {
            0 => TodayModeButton,
            1 => NoteModeButton,
            2 => TodoModeButton,
            3 => SettingsModeButton,
            _ => null
        };
        if (changed && IsLoaded && selected is not null) UiMotion.FadeIn(selected, 170);
    }

    private void NavigationMenu_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = NavigationMenuButton, Placement = PlacementMode.Bottom };

        void Add(ItemsControl parent, string header, RoutedEventHandler action, bool selected = false, bool enabled = true)
        {
            var item = new MenuItem { Header = header, IsCheckable = selected, IsChecked = selected, IsEnabled = enabled };
            item.Click += action;
            parent.Items.Add(item);
        }

        Add(menu, "统一搜索", UnifiedSearch_Click, _overviewMode == OverviewMode.UnifiedSearch);
        Add(menu, "提醒中心", ReminderCenter_Click, _overviewMode == OverviewMode.ReminderCenter);
        Add(menu, "回收站", RecycleBin_Click, _overviewMode == OverviewMode.RecycleBin);

        if (SettingsPanelControl.Visibility == Visibility.Visible)
        {
            var anchors = new MenuItem { Header = "跳到设置区段" };
            Add(anchors, "外观", SettingsNavAppearance_Click);
            Add(anchors, "常规", SettingsNavGeneral_Click);
            Add(anchors, "快捷键", SettingsNavShortcuts_Click);
            Add(anchors, "网络", SettingsNavNetwork_Click);
            Add(anchors, "更新", SettingsNavUpdates_Click);
            menu.Items.Add(anchors);
        }
        else if (!_todayMode && _overviewMode == OverviewMode.None)
        {
            var groups = new MenuItem { Header = "分组" };
            foreach (var group in _groups)
                Add(groups, group.Name, (_, _) => GroupList.SelectedItem = group, Equals(GroupList.SelectedItem, group));
            if (_groups.Count > 0) groups.Items.Add(new Separator());
            Add(groups, (string)AddGroupButton.Content, AddGroup_Click);
            var hasGroup = GroupList.SelectedItem is GroupFilter { Id: not null };
            Add(groups, "重命名分组", RenameGroup_Click, enabled: hasGroup);
            Add(groups, "删除分组", DeleteGroup_Click, enabled: hasGroup);
            menu.Items.Add(groups);
        }

        menu.IsOpen = true;
    }

    private void OpenRowMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: FrameworkElement { ContextMenu: { } menu } } button) return;
        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
        e.Handled = true;
    }

    private void RowMenu_Closed(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu) return;
        menu.Dispatcher.InvokeAsync(() =>
        {
            if (menu.IsOpen) return;
            menu.ClearValue(ContextMenu.PlacementTargetProperty);
            menu.ClearValue(ContextMenu.PlacementProperty);
        }, DispatcherPriority.Background);
    }

    public void RefreshAll()
    {
        if (_refreshingNoteBatch || SettingsPanelControl.Visibility == Visibility.Visible) return;
        _searchTimer.Stop();
        if (_todayMode)
        {
            RefreshToday();
            return;
        }
        if (_overviewMode != OverviewMode.None)
        {
            RefreshOverview();
            return;
        }
        BuildGroupList(_todoMode ? _lastTodoGroup : _lastNoteGroup);
        ApplyFilter();
    }

    private void RefreshToday()
    {
        var focused = TodayView.IsKeyboardFocusWithin ? Keyboard.FocusedElement as UIElement : null;
        TodayView.Refresh(_snapshot, GetNoteText);
        if (focused is null) return;

        Dispatcher.InvokeAsync(() =>
        {
            if (!_todayMode || !IsActive || (focused.IsVisible && IsAncestorOf(focused))) return;
            var current = Keyboard.FocusedElement;
            if (current is null || ReferenceEquals(current, this) || ReferenceEquals(current, focused))
                TodayModeButton.Focus();
        }, DispatcherPriority.Input);
    }

    private void BuildGroupList(GroupFilter? selected)
    {
        var groups = new List<GroupFilter>();
        if (_todoMode)
        {
            groups.AddRange(_snapshot.TodoGroups.OrderBy(group => group.SortOrder).ThenBy(group => group.Name)
                .Select(group => new GroupFilter(group.Id, false, group.Name)));
        }
        else
        {
            var noteGroups = _snapshot.Groups.OrderBy(group => group.SortOrder).ThenBy(group => group.Name).ToArray();
            groups.Add(new GroupFilter(null, false, "全部便签"));
            groups.Add(new GroupFilter(null, true, "未分组"));
            groups.AddRange(noteGroups.Select(group => new GroupFilter(group.Id, false, group.Name)));

            var choices = new List<GroupChoice> { new(null, "未分组") };
            choices.AddRange(noteGroups.Select(group => new GroupChoice(group.Id, group.Name)));
            var target = (BatchGroupCombo.SelectedItem as GroupChoice)?.Id;
            if (!_groupChoices.SequenceEqual(choices)) _groupChoices.ReplaceWith(choices);
            BatchGroupCombo.SelectedItem = _groupChoices.FirstOrDefault(choice => choice.Id == target) ?? _groupChoices[0];
        }

        _updatingGroupList = true;
        try
        {
            if (!_groups.SequenceEqual(groups)) _groups.ReplaceWith(groups);
            GroupList.SelectedItem = _groups.FirstOrDefault(group => group.Id == selected?.Id &&
                group.IsUngrouped == (selected?.IsUngrouped ?? false)) ?? _groups.FirstOrDefault();
        }
        finally
        {
            _updatingGroupList = false;
        }
        RememberGroup();
    }

    private void RememberGroup()
    {
        var group = GroupList.SelectedItem as GroupFilter;
        if (_todoMode) _lastTodoGroup = group; else _lastNoteGroup = group;
        RenameGroupButton.IsEnabled = DeleteGroupButton.IsEnabled = TodoWindowButton.IsEnabled = CreateTodoButton.IsEnabled
            = group?.Id is not null;
    }

    private void ApplyFilter()
    {
        if (_todoMode) ApplyTodoFilter(); else ApplyNoteFilter();
    }

    private void ApplySearch()
    {
        _searchTimer.Stop();
        if (_todayMode || SettingsPanelControl.Visibility == Visibility.Visible) return;
        if (_overviewMode == OverviewMode.None) ApplyFilter();
        else RefreshOverview();
    }

    private void ClearSearch_Click(object sender, RoutedEventArgs e)
    {
        SearchBox.Clear();
        SearchBox.Focus();
        ApplySearch();
    }

    private void SetEmptyState(TextBlock text, Button clear, string emptyMessage, string scope)
    {
        var searching = !string.IsNullOrWhiteSpace(SearchBox.Text);
        text.Text = searching ? $"“{scope}”中没有匹配的结果。" : emptyMessage;
        clear.Visibility = searching ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ApplyNoteFilter()
    {
        if (GroupList.SelectedItem is not GroupFilter filter) return;
        var query = SearchBox.Text.Trim();
        var notes = _snapshot.Notes.Where(note =>
            note.DeletedAt is null &&
            (filter.IsUngrouped ? note.GroupId is null : filter.Id is null || note.GroupId == filter.Id) &&
            (query.Length == 0 || note.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
             GetNoteText(note).Contains(query, StringComparison.CurrentCultureIgnoreCase)))
            .OrderByDescending(note => note.ModifiedAt).ToArray();

        _selectedNotes.IntersectWith(notes.Select(note => note.Id));
        var now = DateTimeOffset.Now;
        UpdateRows(NoteList, _noteRows, notes, row => row.Note.Id, note => note.Id,
            note => new NoteRow(note, GetNoteText, _selectedNotes.Contains(note.Id), now),
            (row, note) => row.Update(note, _selectedNotes.Contains(note.Id), now));
        PageTitle.Text = filter.Name;
        NoteCountText.Text = $"{notes.Length} 张便签";
        SetEmptyState(NoteEmptyText, NoteClearSearchButton, "此分组暂无便签。", filter.Name);
        UpdateNoteBatchState();
    }

    private void ApplyTodoFilter()
    {
        if (_todayMode || !_todoMode || _overviewMode != OverviewMode.None || SettingsPanelControl.Visibility == Visibility.Visible) return;
        if (GroupList.SelectedItem is not GroupFilter { Id: { } groupId } filter)
        {
            _selectedTodos.Clear();
            ReplaceRows(TodoList, _todoRows, [], row => row.Item.Id);
            PageTitle.Text = "待办";
            TodoCountText.Text = "0 项待办";
            SetEmptyState(TodoEmptyText, TodoClearSearchButton, "请先新建待办分组。", "待办");
            UpdateTodoBatchState();
            return;
        }

        var items = _snapshot.TodoItems.Where(item => item.GroupId == groupId && item.DeletedAt is null)
            .OrderBy(item => item.SortOrder).ThenBy(item => item.Title).ToArray();
        var query = SearchBox.Text.Trim();
        HashSet<Guid>? visible = null;
        if (query.Length > 0)
        {
            visible = [];
            var byId = items.ToDictionary(item => item.Id);
            foreach (var item in items)
            {
                if (!item.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase)) continue;
                for (var ancestor = item; visible.Add(ancestor.Id);)
                {
                    if (ancestor.ParentId is not { } parentId || !byId.TryGetValue(parentId, out var parent)) break;
                    ancestor = parent;
                }
            }
        }

        var rows = new List<(TodoItem Item, int Depth)>(items.Length);
        var children = items.ToLookup(item => item.ParentId);
        var stack = new Stack<(TodoItem Item, int Depth)>(children[null].Reverse().Select(item => (item, 0)));
        while (stack.TryPop(out var entry))
        {
            if (visible is not null && !visible.Contains(entry.Item.Id)) continue;
            rows.Add(entry);
            foreach (var child in children[entry.Item.Id].Reverse()) stack.Push((child, entry.Depth + 1));
        }

        _selectedTodos.IntersectWith(rows.Select(row => row.Item.Id));
        var now = DateTimeOffset.Now;
        UpdateRows(TodoList, _todoRows, rows, row => row.Item.Id, entry => entry.Item.Id,
            entry => new TodoRow(entry.Item, entry.Depth, _selectedTodos.Contains(entry.Item.Id), now),
            (row, entry) => row.Update(entry.Item, entry.Depth, _selectedTodos.Contains(entry.Item.Id), now));
        PageTitle.Text = filter.Name;
        TodoCountText.Text = $"{items.Length} 项待办 · 已完成 {items.Count(item => item.IsCompleted)} 项";
        SetEmptyState(TodoEmptyText, TodoClearSearchButton, "此分组暂无待办。", filter.Name);
        UpdateTodoBatchState();
    }

    private string GetNoteText(NoteDocument note)
    {
        if (_noteText.TryGetValue(note.Id, out var cached) && cached.Rtf == note.RtfContent) return cached.Plain;
        var plain = PlainText(note);
        _noteText[note.Id] = (note.RtfContent, plain);
        return plain;
    }

    private static void UpdateRows<TRow, TEntry, TKey>(ListBox list, ResettableRows<TRow> source,
        IReadOnlyList<TEntry> entries, Func<TRow, TKey> rowKey, Func<TEntry, TKey> entryKey,
        Func<TEntry, TRow> create, Action<TRow, TEntry> update)
        where TRow : class where TKey : struct, IEquatable<TKey>
    {
        if (source.Count == entries.Count)
        {
            var index = 0;
            while (index < entries.Count && rowKey(source[index]).Equals(entryKey(entries[index]))) index++;
            if (index == entries.Count)
            {
                for (index = 0; index < entries.Count; index++) update(source[index], entries[index]);
                return;
            }
        }

        var rows = new TRow[entries.Count];
        for (var index = 0; index < rows.Length; index++) rows[index] = create(entries[index]);
        ReplaceRows(list, source, rows, rowKey);
    }

    private static void ReplaceRows<T, TKey>(ListBox list, ResettableRows<T> source, IReadOnlyList<T> rows, Func<T, TKey> id)
        where T : class where TKey : struct, IEquatable<TKey>
    {
        if (source.Count == 0 && rows.Count == 0) return;

        var scroll = list.Template?.FindName("PART_ScrollViewer", list) as ScrollViewer;
        var offset = scroll is null ? 0 : (int)scroll.VerticalOffset;
        TKey? anchor = scroll is not null && offset < source.Count ? id(source[offset]) : null;
        TKey? selected = list.SelectedItem is T selection ? id(selection) : null;
        var focused = Keyboard.FocusedElement as DependencyObject;
        TKey? focusedId = focused is not null &&
            ItemsControl.ContainerFromElement(list, focused) is ListBoxItem { Content: T focusedRow } ? id(focusedRow) : null;

        source.ReplaceWith(rows);
        if (anchor is null && selected is null && focusedId is null) return;

        var restoreOffset = anchor is null;
        T? restoreFocus = default;
        for (var index = 0; index < rows.Count; index++)
        {
            var row = rows[index];
            var rowId = id(row);
            if (anchor is { } anchorId && rowId.Equals(anchorId))
            {
                scroll?.ScrollToVerticalOffset(index);
                restoreOffset = true;
            }
            if (selected is { } selectedId && rowId.Equals(selectedId)) list.SelectedItem = row;
            if (focusedId is { } focusId && rowId.Equals(focusId)) restoreFocus = row;
        }
        if (!restoreOffset && scroll is not null) scroll.ScrollToVerticalOffset(Math.Min(offset, Math.Max(0, rows.Count - 1)));
        if (restoreFocus is { } target)
        {
            list.Dispatcher.InvokeAsync(() =>
            {
                var current = Keyboard.FocusedElement;
                if (list.IsVisible && (current is null || ReferenceEquals(current, focused) || ReferenceEquals(current, list)) &&
                    list.ItemContainerGenerator.ContainerFromItem(target) is ListBoxItem container)
                    container.Focus();
            }, DispatcherPriority.Loaded);
        }
    }

    private static string PlainText(NoteDocument note)
    {
        if (string.IsNullOrWhiteSpace(note.RtfContent)) return string.Empty;
        try
        {
            var bytes = Convert.FromBase64String(note.RtfContent);
            var document = new FlowDocument();
            var range = new TextRange(document.ContentStart, document.ContentEnd);
            using var stream = new MemoryStream(bytes);
            range.Load(stream, DataFormats.Rtf);
            return range.Text.Trim();
        }
        catch (Exception exception) when (exception is FormatException or ArgumentException)
        {
            return note.RtfContent;
        }
    }

    private void TodayMode_Click(object sender, RoutedEventArgs e) => ShowTodayMode();

    private void ShowTodayMode()
    {
        var entering = !_todayMode;
        _overviewMode = OverviewMode.None;
        SetTodayLayout(true);
        SetWorkspaceSelection(0);
        NotePanel.Visibility = TodoPanel.Visibility = OverviewPanel.Visibility = Visibility.Collapsed;
        SettingsPanelControl.Visibility = SearchToolbar.Visibility = Visibility.Collapsed;
        RefreshAll();
        if (entering) UiMotion.SlideIn(TodayView);
    }

    private void NoteMode_Click(object sender, RoutedEventArgs e) => SwitchMode(false);
    private void TodoMode_Click(object sender, RoutedEventArgs e) => SwitchMode(true);

    private void SwitchMode(bool todoMode)
    {
        _searchTimer.Stop();
        var panel = todoMode ? TodoPanel : NotePanel;
        var entering = panel.Visibility != Visibility.Visible;
        SetTodayLayout(false);
        SetWorkspaceSelection(todoMode ? 2 : 1);
        _overviewMode = OverviewMode.None;
        SidebarTitle.Text = "分组";
        SearchToolbar.Visibility = Visibility.Visible;
        GroupActions.Visibility = Visibility.Visible;
        SettingsPanelControl.Visibility = Visibility.Collapsed;
        SettingsNavPanel.Visibility = Visibility.Collapsed; OverviewNavPanel.Visibility = Visibility.Visible;
        OverviewPanel.Visibility = Visibility.Collapsed; GroupList.Visibility = Visibility.Visible;
        AddGroupButton.Visibility = Visibility.Visible; SearchBox.Visibility = Visibility.Visible;
        SearchFilterCombo.Visibility = Visibility.Visible;
        CreateItemButton.Visibility = todoMode ? Visibility.Collapsed : Visibility.Visible;
        _todoMode = todoMode;
        NotePanel.Visibility = todoMode ? Visibility.Collapsed : Visibility.Visible;
        TodoPanel.Visibility = todoMode ? Visibility.Visible : Visibility.Collapsed;
        TodoWindowButton.Visibility = todoMode ? Visibility.Visible : Visibility.Collapsed;
        _updatingSearchScope = true;
        SearchFilterCombo.SelectedIndex = 0;
        _updatingSearchScope = false;
        if (todoMode) SetNoteMultiSelect(false); else SetTodoMultiSelect(false);
        AddGroupButton.Content = todoMode ? "+ 待办分组" : "+ 新建分组";
        SearchBox.ToolTip = todoMode ? "搜索待办标题" : "搜索标题或正文";
        if (todoMode && _snapshot.TodoGroups.Count == 0)
        {
            _snapshot.TodoGroups.Add(new TodoGroup { Name = "我的待办" });
            _changed();
        }
        RefreshAll();
        if (entering) UiMotion.FadeIn(panel);
    }

    private void SearchFilter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingSearchScope || SearchFilterCombo.SelectedItem is not SearchFilterOption option) return;
        _searchTimer.Stop();
        if (option.Filter == SearchFilter.CurrentView)
        {
            if (_todayMode) return;
            if (_overviewMode == OverviewMode.UnifiedSearch) SwitchMode(_todoMode);
            else ApplyFilter();
            return;
        }
        if (_overviewMode == OverviewMode.UnifiedSearch) RefreshOverview();
        else ShowOverview(OverviewMode.UnifiedSearch);
    }

    private void ReminderCenter_Click(object sender, RoutedEventArgs e) => ShowOverview(OverviewMode.ReminderCenter);
    private void RecycleBin_Click(object sender, RoutedEventArgs e) => ShowOverview(OverviewMode.RecycleBin);

    private void UnifiedSearch_Click(object sender, RoutedEventArgs e)
    {
        _updatingSearchScope = true;
        if (SearchFilterCombo.SelectedIndex <= 0) SearchFilterCombo.SelectedIndex = 1;
        _updatingSearchScope = false;
        ShowOverview(OverviewMode.UnifiedSearch);
        SearchBox.Focus();
    }

    private void ShowOverview(OverviewMode mode)
    {
        _searchTimer.Stop();
        var entering = OverviewPanel.Visibility != Visibility.Visible || _overviewMode != mode;
        SetTodayLayout(false);
        SetWorkspaceSelection(-1);
        _overviewMode = mode;
        SidebarTitle.Text = "工作区";
        SearchToolbar.Visibility = Visibility.Visible;
        GroupActions.Visibility = Visibility.Collapsed;
        NotePanel.Visibility = Visibility.Collapsed; TodoPanel.Visibility = Visibility.Collapsed;
        SettingsPanelControl.Visibility = Visibility.Collapsed; OverviewPanel.Visibility = Visibility.Visible;
        GroupList.Visibility = Visibility.Collapsed; SettingsNavPanel.Visibility = Visibility.Collapsed;
        OverviewNavPanel.Visibility = Visibility.Visible; AddGroupButton.Visibility = Visibility.Collapsed;
        SearchBox.Visibility = Visibility.Visible;
        SearchFilterCombo.Visibility = mode == OverviewMode.UnifiedSearch ? Visibility.Visible : Visibility.Collapsed;
        TodoWindowButton.Visibility = Visibility.Collapsed; CreateItemButton.Visibility = Visibility.Collapsed;
        PageTitle.Text = mode switch
        {
            OverviewMode.ReminderCenter => "提醒中心",
            OverviewMode.RecycleBin => "回收站",
            _ => "统一搜索"
        };
        SearchBox.ToolTip = "搜索便签和待办";
        RefreshOverview();
        if (entering) UiMotion.FadeIn(OverviewPanel);
    }

    private void RefreshOverview()
    {
        var rows = new List<OverviewEntry>();
        var now = DateTimeOffset.Now;
        var query = SearchBox.Text.Trim();
        var filter = (SearchFilterCombo.SelectedItem as SearchFilterOption)?.Filter ?? SearchFilter.All;

        if (_overviewMode == OverviewMode.RecycleBin)
        {
            foreach (var note in _snapshot.Notes.Where(note => note.DeletedAt is not null && (query.Length == 0 || note.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                                 GetNoteText(note).Contains(query, StringComparison.CurrentCultureIgnoreCase)))
                         .OrderByDescending(note => note.DeletedAt))
                rows.Add(new OverviewEntry(note, null, "可恢复", $"删除于 {note.DeletedAt!.Value.LocalDateTime:yyyy-MM-dd HH:mm}", true));
            foreach (var todo in _snapshot.TodoItems.Where(item => item.DeletedAt is not null && Matches(item.Title, string.Empty, query))
                         .OrderByDescending(item => item.DeletedAt))
                rows.Add(new OverviewEntry(null, todo, "包含其子级时会一并恢复", $"删除于 {todo.DeletedAt!.Value.LocalDateTime:yyyy-MM-dd HH:mm}", true));
        }
        else
        {
            var notes = _snapshot.Notes.Where(note => note.DeletedAt is null && (query.Length == 0 || note.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                                 GetNoteText(note).Contains(query, StringComparison.CurrentCultureIgnoreCase)));
            var todos = _snapshot.TodoItems.Where(item => item.DeletedAt is null && Matches(item.Title, string.Empty, query));
            if (_overviewMode == OverviewMode.ReminderCenter)
            {
                notes = notes.Where(note => note.ReminderAt is not null);
                todos = todos.Where(item => item.ReminderAt is not null && !item.IsCompleted);
            }
            else
            {
                notes = filter switch
                {
                    SearchFilter.Todos or SearchFilter.CompletedTodos or SearchFilter.IncompleteTodos => [],
                    SearchFilter.WithReminder => notes.Where(note => note.ReminderAt is not null),
                    SearchFilter.Overdue => notes.Where(note => note.IsOverdue(now)),
                    _ => notes
                };
                todos = filter switch
                {
                    SearchFilter.Notes => [],
                    SearchFilter.WithReminder => todos.Where(item => item.ReminderAt is not null),
                    SearchFilter.Overdue => todos.Where(item => item.IsOverdue(now)),
                    SearchFilter.CompletedTodos => todos.Where(item => item.IsCompleted),
                    SearchFilter.IncompleteTodos => todos.Where(item => !item.IsCompleted),
                    _ => todos
                };
            }

            foreach (var note in notes.OrderByDescending(note => note.ReminderAt ?? note.ModifiedAt))
                rows.Add(new OverviewEntry(note, null, null, ReminderStatus(note.ReminderAt, note.IsOverdue(now)), false));
            var groupNames = _snapshot.TodoGroups.ToLookup(group => group.Id, group => group.Name);
            foreach (var todo in todos.OrderByDescending(item => item.ReminderAt ?? item.CompletedAt ?? DateTimeOffset.MinValue))
            {
                var groupName = groupNames[todo.GroupId].FirstOrDefault() ?? "待办";
                var status = todo.IsCompleted ? "已完成" : todo.CountdownPauseRemaining is { } remaining
                    ? PausedCountdownText(remaining) : ReminderStatus(todo.ReminderAt, todo.IsOverdue(now));
                rows.Add(new OverviewEntry(null, todo, groupName, status, false));
            }
        }

        UpdateRows(OverviewList, _overviewRows, rows, row => row.Key, entry => entry.Key,
            entry => new OverviewRow(entry, GetNoteText), (row, entry) => row.Update(entry));
        OverviewCountText.Text = $"{rows.Count} 项";
        var scope = _overviewMode == OverviewMode.UnifiedSearch && SearchFilterCombo.SelectedItem is SearchFilterOption option
            ? option.Name
            : PageTitle.Text;
        var emptyMessage = _overviewMode switch
        {
            OverviewMode.RecycleBin => "回收站为空。",
            OverviewMode.ReminderCenter => "暂无提醒。",
            _ => $"“{scope}”暂无结果。"
        };
        SetEmptyState(OverviewEmptyText, OverviewClearSearchButton, emptyMessage, scope);
    }

    private static bool Matches(string title, string body, string query) =>
        query.Length == 0 || title.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
        body.Contains(query, StringComparison.CurrentCultureIgnoreCase);

    private static string ReminderStatus(DateTimeOffset? due, bool overdue) =>
        due is null ? "未设置提醒" : $"{(overdue ? "已逾期 · " : string.Empty)}{due.Value.LocalDateTime:MM-dd HH:mm:ss}";

    private static string PausedCountdownText(TimeSpan remaining)
    {
        var seconds = (long)Math.Ceiling(remaining.TotalSeconds);
        return $"已暂停 · 剩余 {seconds / 3600:00}:{seconds / 60 % 60:00}:{seconds % 60:00}";
    }

    private void OverviewOpen_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not OverviewRow row) return;
        if (row.Note is { } note) _openNote(note);
        if (row.Todo is { } todo && _snapshot.TodoGroups.FirstOrDefault(group => group.Id == todo.GroupId) is { } group)
            _setTodoGroupVisibility(group, true);
    }

    private void OverviewDuplicate_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not OverviewRow row) return;
        if (row.Note is { } note) _duplicateNote(note);
        else if (row.Todo is { } todo) { ItemLifecycle.DuplicateTodoTree(_snapshot.TodoItems, todo); _changed(); }
        RefreshOverview();
    }

    private void OverviewRestore_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not OverviewRow row) return;
        if (row.Note is { } note) _restoreNote(note);
        else if (row.Todo is { } todo) { ItemLifecycle.RestoreTodoTree(_snapshot, todo); _changed(); }
        RefreshOverview();
    }

    private void OverviewPurge_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not OverviewRow row ||
            MessageBox.Show(this, $"永久删除“{row.Title}”？此操作无法撤销。", "永久删除",
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        if (row.Note is { } note) _purgeNote(note);
        else if (row.Todo is { } todo)
        {
            var ids = TodoPlanner.Descendants(_snapshot.TodoItems, todo.Id, includeDeleted: true)
                .Select(item => item.Id).Append(todo.Id).ToHashSet();
            _snapshot.TodoItems.RemoveAll(item => ids.Contains(item.Id));
            _changed();
        }
        RefreshOverview();
    }

    private void ShowTodoWindow_Click(object sender, RoutedEventArgs e)
    {
        if (GroupList.SelectedItem is GroupFilter { Id: { } groupId } &&
            _snapshot.TodoGroups.FirstOrDefault(group => group.Id == groupId) is { } group)
        {
            _setTodoGroupVisibility(group, true);
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control && SearchBox.IsVisible)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Enter && ReferenceEquals(Keyboard.FocusedElement, SearchBox))
        {
            ApplySearch();
            e.Handled = true;
            return;
        }
        if (e.Key != Key.Escape) return;
        if (TodayCreateButton.TryCloseMenu() || CreateTodoButton.TryCloseMenu())
        {
            e.Handled = true;
            return;
        }

        if (_noteMultiSelect) SetNoteMultiSelect(false);
        if (_todoMultiSelect) SetTodoMultiSelect(false);
    }

    private void ToggleNoteMultiSelect_Click(object sender, RoutedEventArgs e) =>
        SetNoteMultiSelect(!_noteMultiSelect);

    private void ToggleTodoMultiSelect_Click(object sender, RoutedEventArgs e) =>
        SetTodoMultiSelect(!_todoMultiSelect);

    private void SetNoteMultiSelect(bool enabled)
    {
        _noteMultiSelect = enabled;
        SetValue(NoteSelectionVisibilityProperty, enabled ? Visibility.Visible : Visibility.Collapsed);
        NoteBatchActions.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        NoteMultiSelectButton.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        if (!enabled)
        {
            _selectedNotes.Clear();
            foreach (var row in _noteRows) row.IsSelected = false;
        }
        UpdateNoteBatchState();
    }

    private void SetTodoMultiSelect(bool enabled)
    {
        _todoMultiSelect = enabled;
        SetValue(TodoSelectionVisibilityProperty, enabled ? Visibility.Visible : Visibility.Collapsed);
        TodoBatchActions.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        TodoMultiSelectButton.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        if (!enabled)
        {
            _selectedTodos.Clear();
            foreach (var row in _todoRows) row.IsSelected = false;
        }
        UpdateTodoBatchState();
    }

    private void GroupList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingGroupList || !ReferenceEquals(e.Source, GroupList)) return;
        RememberGroup();
        ApplySearch();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (ClearSearchButton is null) return;
        ClearSearchButton.Visibility = SearchBox.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        _searchTimer.Stop();
        _searchTimer.Start();
    }

    private void CreateItem_Click(object sender, RoutedEventArgs e)
    {
        WithNoteRefreshSuspended(() =>
        {
            var note = _createNote();
            if (GroupList.SelectedItem is GroupFilter { Id: { } noteGroupId })
            {
                note.GroupId = noteGroupId;
                _changed();
            }
        });
    }

    private void CreateTodoInSelectedGroup(TodoCreationKind kind)
    {
        if (GroupList.SelectedItem is not GroupFilter { Id: { } groupId }) return;
        if (!TodoCreation.TryAdd(this, _snapshot, groupId, kind, _changed)) return;
        _changed();
        ApplyTodoFilter();
    }

    private void CreateTodayTodo(TodoCreationKind kind)
    {
        var group = _snapshot.TodoGroups.FirstOrDefault(group => group.Id == _lastTodoGroup?.Id)
            ?? _snapshot.TodoGroups.OrderBy(group => group.SortOrder).ThenBy(group => group.Name).FirstOrDefault()
            ?? new TodoGroup { Name = "我的待办", IsHidden = true };
        if (!TodoCreation.TryAdd(this, _snapshot, group.Id, kind, _changed)) return;
        if (!_snapshot.TodoGroups.Contains(group))
        {
            group.SortOrder = _snapshot.TodoGroups.Count;
            _snapshot.TodoGroups.Add(group);
        }
        _lastTodoGroup = new GroupFilter(group.Id, false, group.Name);
        _changed();
        RefreshTodoWorkspace();
    }

    private void OpenNote_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is NoteRow row) _openNote(row.Note);
    }

    private void NoteList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source ||
            HasInteractiveAncestor(source, NoteList) ||
            ItemsControl.ContainerFromElement(NoteList, source) is not ListBoxItem { Content: NoteRow row }) return;
        _openNote(row.Note);
        e.Handled = true;
    }

    private void NoteList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.OriginalSource is not DependencyObject source ||
            HasInteractiveAncestor(source, NoteList) || NoteList.SelectedItem is not NoteRow row) return;
        _openNote(row.Note);
        e.Handled = true;
    }

    private static bool HasInteractiveAncestor(DependencyObject source, ListBox list)
    {
        for (DependencyObject? current = source; current is not null && !ReferenceEquals(current, list);)
        {
            if (current is ButtonBase or ComboBox) return true;
            current = current is Visual ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current);
        }
        return false;
    }

    private void ToggleVisibility_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not NoteRow row) return;
        WithNoteRefreshSuspended(() => _setVisibility(row.Note, row.Note.IsHidden));
    }

    private void DuplicateNote_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is NoteRow row)
            WithNoteRefreshSuspended(() => _duplicateNote(row.Note));
    }

    private void DeleteNote_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not NoteRow row) return;
        if (MessageBox.Show(this, $"\u786e\u5b9a\u5220\u9664\u201c{row.Note.Title}\u201d\u5417\uff1f\u6b64\u64cd\u4f5c\u65e0\u6cd5\u64a4\u9500\u3002", "\u5220\u9664\u4fbf\u7b7e",
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        WithNoteRefreshSuspended(() => _deleteNote(row.Note));
    }

    private void RowGroup_DropDownClosed(object? sender, EventArgs e)
    {
        if (sender is not ComboBox { DataContext: NoteRow row, SelectedItem: GroupChoice choice }) return;
        if (row.Note.GroupId == choice.Id) return;
        row.Note.GroupId = choice.Id;
        row.Note.ModifiedAt = DateTimeOffset.Now;
        _changed();
        ApplyNoteFilter();
    }

    private void NoteSelection_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: NoteRow row } checkBox) return;
        row.IsSelected = checkBox.IsChecked == true;
        SetMembership(_selectedNotes, row.Note.Id, row.IsSelected);
        UpdateNoteBatchState();
    }

    private void SelectAllNotes_Changed(object sender, RoutedEventArgs e)
    {
        if (_updatingSelectAll) return;
        var selected = SelectAllNotesBox.IsChecked == true;
        foreach (var row in _noteRows)
        {
            row.IsSelected = selected;
            SetMembership(_selectedNotes, row.Note.Id, selected);
        }
        UpdateNoteBatchState();
    }

    private void BatchMoveNotes_Click(object sender, RoutedEventArgs e)
    {
        if (BatchGroupCombo.SelectedItem is not GroupChoice choice) return;
        foreach (var note in SelectedNotes())
        {
            note.GroupId = choice.Id;
            note.ModifiedAt = DateTimeOffset.Now;
        }
        _changed();
        ApplyNoteFilter();
    }

    private void BatchShowNotes_Click(object sender, RoutedEventArgs e) => SetSelectedNotesVisibility(true);
    private void BatchHideNotes_Click(object sender, RoutedEventArgs e) => SetSelectedNotesVisibility(false);

    private void SetSelectedNotesVisibility(bool visible)
    {
        var notes = SelectedNotes();
        WithNoteRefreshSuspended(() =>
        {
            foreach (var note in notes) _setVisibility(note, visible);
        });
    }

    private void BatchDeleteNotes_Click(object sender, RoutedEventArgs e)
    {
        var notes = SelectedNotes();
        if (notes.Count == 0 || MessageBox.Show(this, $"\u786e\u5b9a\u5220\u9664\u9009\u4e2d\u7684 {notes.Count} \u5f20\u4fbf\u7b7e\u5417\uff1f\u6b64\u64cd\u4f5c\u65e0\u6cd5\u64a4\u9500\u3002",
                "\u6279\u91cf\u5220\u9664\u4fbf\u7b7e", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        WithNoteRefreshSuspended(() =>
        {
            foreach (var note in notes) _deleteNote(note);
        });
    }

    private void WithNoteRefreshSuspended(Action update)
    {
        _refreshingNoteBatch = true;
        try
        {
            update();
        }
        finally
        {
            _refreshingNoteBatch = false;
            ApplyNoteFilter();
        }
    }

    private List<NoteDocument> SelectedNotes() => _snapshot.Notes.Where(note => note.DeletedAt is null && _selectedNotes.Contains(note.Id)).ToList();

    private void UpdateNoteBatchState()
    {
        var count = _selectedNotes.Count;
        NoteSelectionText.Text = $"\u5df2\u9009 {count} \u9879";
        BatchMoveButton.IsEnabled = BatchShowButton.IsEnabled = BatchHideButton.IsEnabled = BatchDeleteNotesButton.IsEnabled = count > 0;
        _updatingSelectAll = true;
        SelectAllNotesBox.IsChecked = _noteRows.Count > 0 && count == _noteRows.Count;
        _updatingSelectAll = false;
    }

    private void AddGroup_Click(object sender, RoutedEventArgs e)
    {
        var name = PromptForName(_todoMode ? "\u65b0\u5efa\u5f85\u529e\u5206\u7ec4" : "\u65b0\u5efa\u5206\u7ec4", "\u5206\u7ec4\u540d\u79f0", string.Empty);
        if (name is null) return;
        Guid id;
        if (_todoMode)
        {
            var group = new TodoGroup { Name = name, SortOrder = _snapshot.TodoGroups.Count };
            group.Normalize();
            _snapshot.TodoGroups.Add(group);
            id = group.Id;
        }
        else
        {
            var group = new NoteGroup { Name = name, SortOrder = _snapshot.Groups.Count };
            group.Normalize();
            _snapshot.Groups.Add(group);
            id = group.Id;
        }
        var selected = new GroupFilter(id, false, name);
        if (_todoMode) _lastTodoGroup = selected; else _lastNoteGroup = selected;
        _changed();
        RefreshAll();
    }

    private void RenameGroup_Click(object sender, RoutedEventArgs e)
    {
        if (GroupList.SelectedItem is not GroupFilter { Id: { } groupId }) return;
        if (_todoMode)
        {
            var group = _snapshot.TodoGroups.First(item => item.Id == groupId);
            var name = PromptForName("\u91cd\u547d\u540d\u5f85\u529e\u5206\u7ec4", "\u5206\u7ec4\u540d\u79f0", group.Name);
            if (name is null) return;
            group.Name = name;
            group.Normalize();
        }
        else
        {
            var group = _snapshot.Groups.First(item => item.Id == groupId);
            var name = PromptForName("\u91cd\u547d\u540d\u5206\u7ec4", "\u5206\u7ec4\u540d\u79f0", group.Name);
            if (name is null) return;
            group.Name = name;
            group.Normalize();
        }
        _changed();
        RefreshAll();
    }

    private void DeleteGroup_Click(object sender, RoutedEventArgs e)
    {
        if (GroupList.SelectedItem is not GroupFilter { Id: { } groupId }) return;
        if (_todoMode)
        {
            var group = _snapshot.TodoGroups.First(item => item.Id == groupId);
            var count = _snapshot.TodoItems.Count(item => item.GroupId == groupId);
            if (MessageBox.Show(this, $"\u5220\u9664\u5f85\u529e\u5206\u7ec4\u201c{group.Name}\u201d\u53ca\u5176\u4e2d {count} \u9879\u5f85\u529e\uff1f\u6b64\u64cd\u4f5c\u65e0\u6cd5\u64a4\u9500\u3002",
                    "\u5220\u9664\u5f85\u529e\u5206\u7ec4", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            var items = _snapshot.TodoItems.Where(item => item.GroupId == groupId && item.DeletedAt is null);
            MoveTodosToTrash(CollectTodoTrees(items), DateTimeOffset.Now);
            _snapshot.TodoGroups.Remove(group);
            _selectedTodos.Clear();
        }
        else
        {
            var group = _snapshot.Groups.First(item => item.Id == groupId);
            if (MessageBox.Show(this, $"\u5220\u9664\u5206\u7ec4\u201c{group.Name}\u201d\uff1f\u5176\u4e2d\u7684\u4fbf\u7b7e\u4f1a\u79fb\u5230\u672a\u5206\u7ec4\u3002", "\u5220\u9664\u5206\u7ec4",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            foreach (var note in _snapshot.Notes.Where(note => note.GroupId == groupId)) note.GroupId = null;
            _snapshot.Groups.Remove(group);
        }
        _changed();
        RefreshAll();
    }

    private async void TodoComplete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: TodoRow row } checkBox) return;
        await SetTodoCompletionAsync(row.Item, checkBox.IsChecked == true, row);
    }

    private async void ToggleTodayTodo(TodoItem item) => await SetTodoCompletionAsync(item, !item.IsCompleted);

    private async Task SetTodoCompletionAsync(TodoItem item, bool complete, TodoRow? row = null)
    {
        if (!IsActiveTodo(item)) return;
        var generation = ++_nextCompletionGeneration;
        _completionGenerations[item.Id] = generation;
        var now = DateTimeOffset.Now;
        TodoPlanner.SetCompleted(item, complete, now);
        if (row is not null) row.Update(item, row.Depth, row.IsSelected, now);
        _changed();
        if (complete)
        {
            if (row is not null && UiMotion.Enabled) await Task.Delay(180);
            if (!_completionGenerations.TryGetValue(item.Id, out var currentGeneration) || currentGeneration != generation) return;
            _completionGenerations.Remove(item.Id);
            if (IsActiveTodo(item) && item.IsCompleted) CompleteEligibleAncestors(item);
        }
        else _completionGenerations.Remove(item.Id);
        RefreshTodoWorkspace();
    }

    private void CompleteEligibleAncestors(TodoItem item)
    {
        var completed = TodoPlanner.CompleteEligibleAncestors(_snapshot.TodoItems, item, DateTimeOffset.Now, parent =>
            _snapshot.Settings.AutoCompleteParentTodo || TodoDialogs.ConfirmParentCompletion(this, parent.Title));
        if (completed.Count > 0)
        {
            _changed();
        }
    }
    private void AddChildTodo_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is TodoRow parent) AddChildTodo(parent.Item);
    }

    private bool IsActiveTodo(TodoItem item) => item.DeletedAt is null && _snapshot.TodoItems.Contains(item);

    private void AddChildTodo(TodoItem parent)
    {
        if (!IsActiveTodo(parent)) return;
        var title = PromptForName("\u65b0\u589e\u5b50\u5f85\u529e", "\u5f85\u529e\u4e8b\u9879", string.Empty);
        if (title is null || !IsActiveTodo(parent)) return;
        _snapshot.TodoItems.Add(new TodoItem
        {
            GroupId = parent.GroupId,
            ParentId = parent.Id,
            Title = title,
            SortOrder = _snapshot.TodoItems.Count(item => item.ParentId == parent.Id)
        });
        _changed();
        RefreshTodoWorkspace();
    }

    private void TodoQuickDelay_Requested(object? sender, TodoQuickDelayEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TodoRow row }) ApplyTodoQuickDelay(row.Item, e);
    }

    private void ApplyTodoQuickDelay(TodoItem item, TodoQuickDelayEventArgs e)
    {
        e.RefreshAfterApply = RefreshTodoWorkspace;
        var previous = (item.ReminderAt, item.ReminderLevel, item.ReminderState, item.LastTriggeredAt, item.CountdownPauseRemaining);
        TodoQuickDelay.Apply(this, _snapshot, item, e, _changed);
        if (previous != (item.ReminderAt, item.ReminderLevel, item.ReminderState, item.LastTriggeredAt, item.CountdownPauseRemaining))
            RefreshTodoWorkspace();
    }

    private void ToggleCountdownPause(TodoItem item)
    {
        if (!IsActiveTodo(item) || !TodoPlanner.ToggleCountdownPause(item, DateTimeOffset.Now)) return;
        _changed();
        RefreshTodoWorkspace();
    }

    private void RefreshTodoWorkspace()
    {
        if (_todayMode || _overviewMode != OverviewMode.None) RefreshAll();
        else ApplyTodoFilter();
    }

    private void RenameTodo_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not TodoRow row) return;
        var title = PromptForName("\u91cd\u547d\u540d\u5f85\u529e", "\u5f85\u529e\u4e8b\u9879", row.Item.Title);
        if (title is null) return;
        row.Item.Title = title.Trim();
        _changed();
        ApplyTodoFilter();
    }

    private void SetTodoReminder_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is TodoRow row) EditTodoReminder(row.Item);
    }

    private void EditTodoReminder(TodoItem item)
    {
        if (!IsActiveTodo(item) || !TodoCreation.EditReminder(this, _snapshot.Settings, item, _changed)) return;
        _changed();
        RefreshTodoWorkspace();
    }
    private void DuplicateTodo_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not TodoRow row) return;
        ItemLifecycle.DuplicateTodoTree(_snapshot.TodoItems, row.Item);
        _changed();
        ApplyTodoFilter();
    }

    private void DeleteTodo_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not TodoRow row) return;
        var descendants = TodoPlanner.Descendants(_snapshot.TodoItems, row.Item.Id);
        var suffix = descendants.Count == 0 ? string.Empty : $"\u53ca\u5176 {descendants.Count} \u9879\u5b50\u5f85\u529e";
        if (MessageBox.Show(this, $"\u786e\u5b9a\u5220\u9664\u201c{row.Item.Title}\u201d{suffix}\u5417\uff1f\u6b64\u64cd\u4f5c\u65e0\u6cd5\u64a4\u9500\u3002", "\u5220\u9664\u5f85\u529e",
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        var ids = ItemLifecycle.MoveTodoTreeToTrash(_snapshot.TodoItems, row.Item, DateTimeOffset.Now);
        _selectedTodos.ExceptWith(ids);
        _changed();
        ApplyTodoFilter();
    }

    private void TodoSelection_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: TodoRow row } checkBox) return;
        row.IsSelected = checkBox.IsChecked == true;
        SetMembership(_selectedTodos, row.Item.Id, row.IsSelected);
        UpdateTodoBatchState();
    }

    private void SelectAllTodos_Changed(object sender, RoutedEventArgs e)
    {
        if (_updatingSelectAll) return;
        var selected = SelectAllTodosBox.IsChecked == true;
        foreach (var row in _todoRows)
        {
            row.IsSelected = selected;
            SetMembership(_selectedTodos, row.Item.Id, selected);
        }
        UpdateTodoBatchState();
    }

    private void BatchReminderTodos_Click(object sender, RoutedEventArgs e)
    {
        var items = SelectedTodos();
        if (items.Count == 0 || !TryPromptForReminder($"为 {items.Count} 项待办统一设置提醒",
                items[0].ReminderAt, items[0].ReminderLevel, false, out var due, out var level) ||
            due is not { } value) return;
        foreach (var item in items) TodoPlanner.Schedule(item, value, level);
        _changed();
        ApplyTodoFilter();
    }
    private void BatchClearReminderTodos_Click(object sender, RoutedEventArgs e)
    {
        var items = SelectedTodos();
        if (items.Count == 0) return;
        foreach (var item in items) TodoPlanner.ClearReminder(item);
        _changed();
        ApplyTodoFilter();
    }

    private void BatchDeleteTodos_Click(object sender, RoutedEventArgs e)
    {
        var selected = SelectedTodos();
        if (selected.Count == 0) return;
        var items = CollectTodoTrees(selected);
        if (MessageBox.Show(this, $"\u786e\u5b9a\u5220\u9664\u9009\u4e2d\u7684\u5f85\u529e\u53ca\u5176\u5b50\u5f85\u529e\uff0c\u5171 {items.Count} \u9879\u5417\uff1f\u6b64\u64cd\u4f5c\u65e0\u6cd5\u64a4\u9500\u3002",
                "\u6279\u91cf\u5220\u9664\u5f85\u529e", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        MoveTodosToTrash(CollectTodoTrees(selected.Where(item => item.DeletedAt is null)), DateTimeOffset.Now);
        _changed();
        ApplyTodoFilter();
    }

    private List<TodoItem> CollectTodoTrees(IEnumerable<TodoItem> roots)
    {
        var children = _snapshot.TodoItems.Where(item => item.DeletedAt is null).ToLookup(item => item.ParentId);
        var pending = new Stack<TodoItem>(roots);
        var seen = new HashSet<Guid>();
        var items = new List<TodoItem>();
        while (pending.TryPop(out var item))
        {
            if (!seen.Add(item.Id)) continue;
            items.Add(item);
            foreach (var child in children[item.Id]) pending.Push(child);
        }
        return items;
    }

    private void MoveTodosToTrash(IEnumerable<TodoItem> items, DateTimeOffset now)
    {
        foreach (var item in items)
        {
            item.DeletedAt = now;
            TodoPlanner.Dismiss(item);
            _selectedTodos.Remove(item.Id);
        }
    }

    private List<TodoItem> SelectedTodos() => _snapshot.TodoItems.Where(item => item.DeletedAt is null && _selectedTodos.Contains(item.Id)).ToList();

    private void UpdateTodoBatchState()
    {
        var count = _selectedTodos.Count;
        TodoSelectionText.Text = $"\u5df2\u9009 {count} \u9879";
        BatchReminderButton.IsEnabled = BatchClearReminderButton.IsEnabled = BatchDeleteTodosButton.IsEnabled = count > 0;
        _updatingSelectAll = true;
        SelectAllTodosBox.IsChecked = _todoRows.Count > 0 && count == _todoRows.Count;
        _updatingSelectAll = false;
    }

    private static void SetMembership(HashSet<Guid> ids, Guid id, bool selected)
    {
        if (selected) ids.Add(id); else ids.Remove(id);
    }

    private string? PromptForName(string title, string label, string initial) => TodoDialogs.PromptForTitle(this, title, initial, label);

    private bool TryPromptForReminder(
        string title,
        DateTimeOffset? initial,
        ReminderLevel initialLevel,
        bool allowClear,
        out DateTimeOffset? due,
        out ReminderLevel level)
    {
        var result = TodoDialogs.PromptForReminder(this, title, initial, initialLevel, allowClear);
        if (result is null)
        {
            due = null;
            level = initialLevel;
            return false;
        }

        due = result.Value.Due;
        level = result.Value.Level;
        return true;
    }
    public sealed record GroupChoice(Guid? Id, string Name);

    private sealed record GroupFilter(Guid? Id, bool IsUngrouped, string Name)
    {
        public override string ToString() => Name;
    }

    private sealed class NoteRow(NoteDocument note, Func<NoteDocument, string> getNoteText, bool selected,
        DateTimeOffset now) : SelectableRow(selected)
    {
        private string _title = note.Title;
        private Guid? _groupId = note.GroupId;
        private bool _hidden = note.IsHidden;
        private string _rtf = note.RtfContent;
        private string? _preview;
        private DateTime? _due = note.ReminderAt?.LocalDateTime;
        private bool _overdue = note.IsOverdue(now);

        public NoteDocument Note { get; private set; } = note;
        public string Title => _title;
        public Guid? GroupId => _groupId;
        public string Preview => _preview ??= PreviewText(getNoteText(Note));
        public string ToggleGlyph => _hidden ? "\uE8A7" : "\uE711";
        public string ReminderText => _due is { } due ? $"{(_overdue ? "已逾期 · " : string.Empty)}{due:MM-dd HH:mm:ss}" : "未设置";
        public bool IsOverdue => _overdue;

        public void Update(NoteDocument current, bool isSelected, DateTimeOffset time)
        {
            Note = current;
            IsSelected = isSelected;
            SetField(ref _title, current.Title, nameof(Title));
            SetField(ref _groupId, current.GroupId, nameof(GroupId));
            SetField(ref _hidden, current.IsHidden, nameof(ToggleGlyph));

            if (_rtf != current.RtfContent)
            {
                _rtf = current.RtfContent;
                var previous = _preview;
                _preview = null;
                if (previous is not null && previous != Preview) OnPropertyChanged(nameof(Preview));
            }

            var due = current.ReminderAt?.LocalDateTime;
            var overdue = current.IsOverdue(time);
            if (_due != due || _overdue != overdue)
            {
                var previous = ReminderText;
                _due = due;
                SetField(ref _overdue, overdue, nameof(IsOverdue));
                if (previous != ReminderText) OnPropertyChanged(nameof(ReminderText));
            }
        }
    }

    private static string PreviewText(string text) =>
        string.IsNullOrWhiteSpace(text) ? "暂无正文" : text.ReplaceLineEndings(" ");

    private abstract class Row : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        protected bool SetField<T>(ref T field, T value, string property)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value;
            OnPropertyChanged(property);
            return true;
        }

        protected void OnPropertyChanged(string property) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
    }

    private abstract class SelectableRow(bool selected) : Row
    {
        private bool _isSelected = selected;

        public bool IsSelected
        {
            get => _isSelected;
            set => SetField(ref _isSelected, value, nameof(IsSelected));
        }
    }

    private sealed class ResettableRows<T> : ObservableCollection<T>
    {
        public void ReplaceWith(IReadOnlyList<T> rows)
        {
            CheckReentrancy();
            Items.Clear();
            foreach (var row in rows) Items.Add(row);
            OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
            OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
        }
    }

    private enum OverviewMode { None, UnifiedSearch, ReminderCenter, RecycleBin }
    private enum SearchFilter { CurrentView, All, Notes, Todos, WithReminder, Overdue, CompletedTodos, IncompleteTodos }
    private sealed record SearchFilterOption(SearchFilter Filter, string Name)
    {
        public override string ToString() => Name;
    }

    private readonly record struct OverviewEntry(NoteDocument? Note, TodoItem? Todo, string? Subtitle, string Status, bool IsTrash)
    {
        public (bool IsNote, Guid Id) Key => (Note is not null, Note?.Id ?? Todo!.Id);
        public string Kind => Note is not null ? "便签" : TodoCreation.Label(Todo!.Kind);
        public string Title => Note is { } note ? note.Title : Todo!.Title;
        public string? Rtf => Subtitle is null ? Note?.RtfContent : null;
    }

    private sealed class OverviewRow(OverviewEntry entry, Func<NoteDocument, string> getNoteText) : Row
    {
        private OverviewEntry _entry = entry;
        private string _kind = entry.Kind;
        private string _title = entry.Title;
        private string? _rtf = entry.Rtf;
        private string? _preview;

        public (bool IsNote, Guid Id) Key => _entry.Key;
        public string Kind => _kind;
        public string Title => _title;
        public string Subtitle => _entry.Subtitle ?? (_preview ??= PreviewText(getNoteText(Note!)));
        public string Status => _entry.Status;
        public NoteDocument? Note => _entry.Note;
        public TodoItem? Todo => _entry.Todo;
        public bool IsTrash => _entry.IsTrash;
        public bool IsOverdue => Status.StartsWith("已逾期", StringComparison.Ordinal);
        public Visibility OpenVisibility => IsTrash ? Visibility.Collapsed : Visibility.Visible;
        public Visibility DuplicateVisibility => IsTrash ? Visibility.Collapsed : Visibility.Visible;
        public Visibility RestoreVisibility => IsTrash ? Visibility.Visible : Visibility.Collapsed;
        public Visibility PurgeVisibility => IsTrash ? Visibility.Visible : Visibility.Collapsed;

        public void Update(OverviewEntry current)
        {
            var previous = _entry;
            var wasOverdue = IsOverdue;
            _entry = current;
            SetField(ref _kind, current.Kind, nameof(Kind));
            SetField(ref _title, current.Title, nameof(Title));
            if (previous.Status != current.Status) OnPropertyChanged(nameof(Status));
            if (wasOverdue != IsOverdue) OnPropertyChanged(nameof(IsOverdue));
            if (previous.IsTrash != current.IsTrash)
            {
                OnPropertyChanged(nameof(OpenVisibility));
                OnPropertyChanged(nameof(DuplicateVisibility));
                OnPropertyChanged(nameof(RestoreVisibility));
                OnPropertyChanged(nameof(PurgeVisibility));
            }

            if (previous.Subtitle != current.Subtitle || _rtf != current.Rtf)
            {
                _rtf = current.Rtf;
                var priorSubtitle = previous.Subtitle ?? _preview;
                _preview = null;
                if (priorSubtitle is not null && priorSubtitle != Subtitle) OnPropertyChanged(nameof(Subtitle));
            }
        }
    }

    private sealed class TodoRow(TodoItem item, int depth, bool selected, DateTimeOffset now) : SelectableRow(selected)
    {
        private string _title = item.Title;
        private int _depth = depth;
        private TodoCreationKind _kind = item.Kind;
        private bool _completed = item.IsCompleted;
        private bool _overdue = item.IsOverdue(now);
        private DateTime? _due = item.ReminderAt?.LocalDateTime;
        private ReminderLevel _level = item.ReminderLevel;
        private TimeSpan? _pauseRemaining = item.CountdownPauseRemaining;

        public TodoItem Item { get; private set; } = item;
        public int Depth => _depth;
        public Thickness Indent => new(Math.Min(Depth, 3) * 16, 0, 0, 0);
        public string Title => _title;
        public string AccessibleTitle => Depth == 0 ? Title : $"{Title}（第 {Depth + 1} 层）";
        public bool IsCompleted => _completed;
        public bool IsOverdue => _overdue;
        public string ReminderText => _pauseRemaining is { } remaining ? PausedCountdownText(remaining)
            : _due is not { } due ? "未设置"
            : $"{(_overdue ? "已逾期 · " : string.Empty)}{due:MM-dd HH:mm:ss} · {LevelLabel(_level)}";

        private static string LevelLabel(ReminderLevel level) => level switch
        {
            ReminderLevel.Weak => "弱提醒",
            ReminderLevel.Normal => "普通提醒",
            ReminderLevel.Strong => "强提醒",
            ReminderLevel.Ultra => "超强提醒",
            _ => "提醒"
        };

        public void Update(TodoItem current, int currentDepth, bool isSelected, DateTimeOffset time)
        {
            Item = current;
            IsSelected = isSelected;
            SetField(ref _kind, current.Kind, nameof(Item));
            var titleChanged = SetField(ref _title, current.Title, nameof(Title));
            if (_depth != currentDepth)
            {
                var previous = Indent;
                _depth = currentDepth;
                if (previous != Indent) OnPropertyChanged(nameof(Indent));
                titleChanged = true;
            }
            if (titleChanged) OnPropertyChanged(nameof(AccessibleTitle));

            var due = current.ReminderAt?.LocalDateTime;
            var overdue = current.IsOverdue(time);
            if (_due != due || _level != current.ReminderLevel || _overdue != overdue ||
                _pauseRemaining != current.CountdownPauseRemaining)
            {
                var previous = ReminderText;
                _due = due;
                _level = current.ReminderLevel;
                _pauseRemaining = current.CountdownPauseRemaining;
                SetField(ref _overdue, overdue, nameof(IsOverdue));
                if (previous != ReminderText) OnPropertyChanged(nameof(ReminderText));
            }
            SetField(ref _completed, current.IsCompleted, nameof(IsCompleted));
        }
    }
}
