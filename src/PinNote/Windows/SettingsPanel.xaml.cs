using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PinNote.Core.Models;
using PinNote.Infrastructure;
using PinNote.Services;

namespace PinNote.Windows;

public sealed partial class SettingsPanel : UserControl
{
    public event EventHandler? CancelRequested;
    private readonly AppSettings _settings;
    private readonly Func<AppSettings, string?> _apply;
    private readonly Func<UpdateNetworkSettings, Task<string>> _checkForUpdates;
    private readonly ObservableCollection<GithubProxyEditorRow> _githubProxies = [];

    public SettingsPanel(
        AppSettings settings,
        Func<AppSettings, string?> apply,
        Func<UpdateNetworkSettings, Task<string>> checkForUpdates,
        Version currentVersion)
    {
        InitializeComponent();
        _settings = settings;
        _apply = apply;
        _checkForUpdates = checkForUpdates;
        StartWithWindowsBox.IsChecked = settings.StartWithWindows;
        MaterialBox.IsChecked = settings.EnableMaterial;
        ReduceMotionBox.IsChecked = settings.ReduceMotion;
        ColorThemeBox.ItemsSource = UiTheme.Choices;
        ColorThemeBox.SelectedValue = settings.ColorTheme;
        CardColorThemeBox.ItemsSource = UiTheme.CardChoices;
        CardColorThemeBox.SelectedItem = UiTheme.CardChoices.First(choice => choice.Value == settings.CardColorTheme);
        AutoCompleteParentTodoBox.IsChecked = settings.AutoCompleteParentTodo;
        RecycleBinDaysBox.Text = settings.RecycleBinRetentionDays.ToString();
        AutoUpdateBox.IsChecked = settings.AutoUpdateEnabled;
        CurrentVersionText.Text = $"当前版本 {currentVersion.ToString(3)}";
        NewNoteHotkeyEnabledBox.IsChecked = settings.NewNoteHotkeyEnabled;
        NewNoteHotkeyBox.Text = settings.NewNoteHotkey;
        NewTodoHotkeyEnabledBox.IsChecked = settings.NewTodoHotkeyEnabled;
        NewTodoHotkeyBox.Text = settings.NewTodoHotkey;
        ManagerHotkeyEnabledBox.IsChecked = settings.ManagerHotkeyEnabled;
        ManagerHotkeyBox.Text = settings.ManagerHotkey;
        foreach (var proxy in settings.UpdateNetwork.Normalize().GithubProxies ?? [])
        {
            _githubProxies.Add(new GithubProxyEditorRow(proxy));
        }
        GithubProxyGrid.ItemsSource = _githubProxies;
        HttpProxyBox.Text = settings.UpdateNetwork.Normalize().HttpProxy ?? string.Empty;
    }

    private void SettingsPanel_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged && RootSurface is not null)
        {
            RootSurface.Tag = e.NewSize.Width < 760 ? "Narrow" : "Wide";
            var windowWidth = Window.GetWindow(this)?.ActualWidth ?? e.NewSize.Width;
            JumpButton.Visibility = windowWidth < 760 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void JumpButton_Click(object sender, RoutedEventArgs e)
    {
        if (JumpButton.ContextMenu is { } menu)
        {
            menu.PlacementTarget = JumpButton;
            menu.IsOpen = true;
        }
    }

    private void JumpSection_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string section })
        {
            ScrollToSection(section);
        }
    }

    internal void ScrollToSection(string section)
    {
        var target = section switch
        {
            "appearance" => AppearanceSection,
            "shortcuts" => ShortcutSection,
            "network" => NetworkSection,
            "updates" => UpdateSection,
            _ => GeneralSection
        };
        SettingsScrollViewer.ScrollToVerticalOffset(target.TranslatePoint(new Point(0, 0), SettingsScrollViewer).Y + SettingsScrollViewer.VerticalOffset);
    }

    private async void CheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (!TryBuildNetworkSettings(out var networkSettings))
        {
            return;
        }
        CheckUpdateButton.IsEnabled = false;
        UpdateStatusText.Text = "正在检查…";
        try
        {
            UpdateStatusText.Text = await _checkForUpdates(networkSettings);
        }
        catch (Exception exception)
        {
            UpdateStatusText.Text = $"检查失败：{exception.Message}";
        }
        finally
        {
            CheckUpdateButton.IsEnabled = true;
        }
    }

    private void AddProxy_Click(object sender, RoutedEventArgs e)
    {
        var row = new GithubProxyEditorRow(new GithubProxySetting("https://", 5));
        _githubProxies.Add(row);
        GithubProxyGrid.SelectedItem = row;
        GithubProxyGrid.ScrollIntoView(row);
    }

    private void RemoveProxy_Click(object sender, RoutedEventArgs e)
    {
        if (GithubProxyGrid.SelectedItem is not GithubProxyEditorRow row)
        {
            return;
        }
        if (row.IsDirect)
        {
            ShowProxyError(row, "GitHub 直连不可删除，可将优先级设为 0 来禁用。", priority: true);
            return;
        }
        _githubProxies.Remove(row);
        ClearStatus(GithubProxyErrorText);
    }

    private void GithubProxyGrid_BeginningEdit(object sender, DataGridBeginningEditEventArgs e)
    {
        if (e.Row.Item is GithubProxyEditorRow { IsDirect: true } && e.Column.DisplayIndex == 0)
        {
            e.Cancel = true;
        }
    }

    private void HotkeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Tab or Key.Escape)
        {
            return;
        }
        e.Handled = true;
        if (GlobalHotkeyService.TryFromKeyEvent(e, out var normalized))
        {
            ((TextBox)sender).Text = normalized;
            ClearStatus(ShortcutErrorText);
        }
    }

    private void ResetNewNoteHotkey_Click(object sender, RoutedEventArgs e)
    {
        NewNoteHotkeyBox.Text = AppSettings.DefaultNewNoteHotkey;
        NewNoteHotkeyEnabledBox.IsChecked = true;
        ClearStatus(ShortcutErrorText);
    }

    private void ResetNewTodoHotkey_Click(object sender, RoutedEventArgs e)
    {
        NewTodoHotkeyBox.Text = AppSettings.DefaultNewTodoHotkey;
        NewTodoHotkeyEnabledBox.IsChecked = true;
        ClearStatus(ShortcutErrorText);
    }

    private void ResetManagerHotkey_Click(object sender, RoutedEventArgs e)
    {
        ManagerHotkeyBox.Text = AppSettings.DefaultManagerHotkey;
        ManagerHotkeyEnabledBox.IsChecked = true;
        ClearStatus(ShortcutErrorText);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        RecycleBinErrorText.Text = string.Empty;
        ShortcutErrorText.Text = string.Empty;
        GithubProxyErrorText.Text = string.Empty;
        HttpProxyErrorText.Text = string.Empty;
        var candidate = _settings.Clone();
        candidate.StartWithWindows = StartWithWindowsBox.IsChecked == true;
        candidate.EnableMaterial = MaterialBox.IsChecked == true;
        candidate.ReduceMotion = ReduceMotionBox.IsChecked == true;
        candidate.ColorTheme = (AppColorTheme?)ColorThemeBox.SelectedValue ?? AppColorTheme.Plum;
        candidate.CardColorTheme = (CardColorThemeBox.SelectedItem as UiTheme.ThemeChoice)?.Value;
        candidate.AutoCompleteParentTodo = AutoCompleteParentTodoBox.IsChecked == true;
        if (!int.TryParse(RecycleBinDaysBox.Text.Trim(), out var retentionDays) || retentionDays is < 1 or > 3650)
        {
            ShowFieldError(RecycleBinErrorText, "回收站保留天数必须是 1 到 3650 之间的整数。", RecycleBinDaysBox);
            return;
        }
        candidate.RecycleBinRetentionDays = retentionDays;
        candidate.AutoUpdateEnabled = AutoUpdateBox.IsChecked == true;
        candidate.NewNoteHotkeyEnabled = NewNoteHotkeyEnabledBox.IsChecked == true;
        candidate.NewNoteHotkey = NewNoteHotkeyBox.Text;
        candidate.NewTodoHotkeyEnabled = NewTodoHotkeyEnabledBox.IsChecked == true;
        candidate.NewTodoHotkey = NewTodoHotkeyBox.Text;
        candidate.ManagerHotkeyEnabled = ManagerHotkeyEnabledBox.IsChecked == true;
        candidate.ManagerHotkey = ManagerHotkeyBox.Text;
        var invalidHotkey = FindInvalidHotkey(candidate);
        if (invalidHotkey is not null)
        {
            ShowFieldError(ShortcutErrorText, "请输入至少含 Ctrl、Shift 或 Alt 中一个修饰键的快捷键。", invalidHotkey);
            return;
        }
        if (!TryBuildNetworkSettings(out var networkSettings))
        {
            return;
        }
        candidate.UpdateNetwork = networkSettings;

        var error = _apply(candidate);
        if (error is not null)
        {
            if (error.StartsWith("开机启动", StringComparison.Ordinal))
            {
                SetStatus(error, isError: true);
                StartWithWindowsBox.Focus();
            }
            else
            {
                var hotkey = FindAdjustedHotkey(candidate);
                ShowFieldError(ShortcutErrorText, error, hotkey);
            }
            return;
        }
        SetStatus("设置已保存");
    }

    private bool TryBuildNetworkSettings(out UpdateNetworkSettings settings)
    {
        GithubProxyErrorText.Text = string.Empty;
        HttpProxyErrorText.Text = string.Empty;
        GithubProxyGrid.CommitEdit(DataGridEditingUnit.Cell, true);
        GithubProxyGrid.CommitEdit(DataGridEditingUnit.Row, true);
        var proxies = new List<GithubProxySetting>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in _githubProxies)
        {
            if (row.IsDirect)
            {
                proxies.Add(new GithubProxySetting(string.Empty, row.Priority, true));
                continue;
            }
            if (!UpdateNetworkSettings.TryNormalizeGithubProxy(row.Address, out var baseUrl))
            {
                ShowProxyError(row, "请输入完整的 http:// 或 https:// 前缀地址，地址中不能含查询参数。");
                settings = UpdateNetworkSettings.Default;
                return false;
            }
            if (!seen.Add(baseUrl))
            {
                ShowProxyError(row, "这个 GitHub 前缀已经添加。");
                settings = UpdateNetworkSettings.Default;
                return false;
            }
            proxies.Add(new GithubProxySetting(baseUrl, row.Priority));
        }

        if (proxies.All(item => item.Priority == 0))
        {
            ShowProxyError(_githubProxies.FirstOrDefault(), "至少有一条 GitHub 线路的优先级需设为 1 到 10。", priority: true);
            settings = UpdateNetworkSettings.Default;
            return false;
        }
        if (!UpdateNetworkSettings.TryNormalizeHttpProxy(HttpProxyBox.Text, out var httpProxy))
        {
            ShowFieldError(HttpProxyErrorText, "请填写类似 http://127.0.0.1:7890 的地址，地址中不能含账号密码。", HttpProxyBox);
            settings = UpdateNetworkSettings.Default;
            return false;
        }

        SetStatus(string.Empty);
        settings = new UpdateNetworkSettings(proxies, httpProxy).Normalize();
        return true;
    }

    private FrameworkElement? FindInvalidHotkey(AppSettings candidate)
    {
        if (candidate.NewNoteHotkeyEnabled && !GlobalHotkeyService.TryNormalize(candidate.NewNoteHotkey, out _))
        {
            return NewNoteHotkeyBox;
        }
        if (candidate.NewTodoHotkeyEnabled && !GlobalHotkeyService.TryNormalize(candidate.NewTodoHotkey, out _))
        {
            return NewTodoHotkeyBox;
        }
        return candidate.ManagerHotkeyEnabled && !GlobalHotkeyService.TryNormalize(candidate.ManagerHotkey, out _)
            ? ManagerHotkeyBox
            : null;
    }

    private FrameworkElement FindAdjustedHotkey(AppSettings candidate)
    {
        if (candidate.NewNoteHotkeyEnabled != (NewNoteHotkeyEnabledBox.IsChecked == true))
        {
            return NewNoteHotkeyBox;
        }
        if (candidate.NewTodoHotkeyEnabled != (NewTodoHotkeyEnabledBox.IsChecked == true))
        {
            return NewTodoHotkeyBox;
        }
        return candidate.ManagerHotkeyEnabled != (ManagerHotkeyEnabledBox.IsChecked == true)
            ? ManagerHotkeyBox
            : NewNoteHotkeyEnabledBox;
    }

    private void ShowProxyError(GithubProxyEditorRow? row, string message, bool priority = false)
    {
        ShowFieldError(GithubProxyErrorText, message, GithubProxyGrid);
        if (row is not null)
        {
            var column = GithubProxyGrid.Columns[priority ? 1 : 0];
            GithubProxyGrid.SelectedItem = row;
            GithubProxyGrid.CurrentCell = new DataGridCellInfo(row, column);
            GithubProxyGrid.ScrollIntoView(row, column);
            GithubProxyGrid.UpdateLayout();
            if (column.GetCellContent(row) is { } content && VisualTreeHelper.GetParent(content) is DataGridCell cell)
            {
                cell.Focus();
            }
        }
    }

    private void ShowFieldError(TextBlock fieldError, string message, FrameworkElement input)
    {
        fieldError.Text = message;
        SetStatus("请检查所标出的设置。", isError: true);
        input.BringIntoView();
        input.Focus();
    }

    private void ClearStatus(TextBlock fieldError)
    {
        fieldError.Text = string.Empty;
        SetStatus(string.Empty);
    }

    private void SetStatus(string message, bool isError = false)
    {
        ErrorText.Text = message;
        ErrorText.SetResourceReference(TextBlock.ForegroundProperty, isError ? "DangerBrush" : "TextSecondaryBrush");
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => CancelRequested?.Invoke(this, EventArgs.Empty);
}

internal sealed class GithubProxyEditorRow
{
    public GithubProxyEditorRow(GithubProxySetting setting)
    {
        IsDirect = setting.IsDirect;
        Address = setting.IsDirect ? "GitHub 直连（不拼接前缀）" : setting.BaseUrl;
        Priority = setting.Priority;
    }

    public string Address { get; set; }
    public int Priority { get; set; }
    public bool IsDirect { get; }
}
