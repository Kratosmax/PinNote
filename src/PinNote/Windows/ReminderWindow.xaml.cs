using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PinNote.Core.Models;
using PinNote.Core.Reminders;
using PinNote.Infrastructure;

namespace PinNote.Windows;

public sealed partial class ReminderWindow : Window
{
    private readonly ReminderLevel _level;
    private bool _handled;
    private bool _presented;

    public ReminderWindow(NoteDocument note, string preview, bool materialEnabled)
        : this(note.Title, preview, note.ReminderLevel, materialEnabled, "便签", note.ReminderAt)
    {
    }

    public ReminderWindow(string title, string preview, ReminderLevel level, bool materialEnabled, string itemType)
        : this(title, preview, level, materialEnabled, itemType, dueAt: null)
    {
    }

    public ReminderWindow(string title, string preview, ReminderLevel level, bool materialEnabled, string itemType, DateTimeOffset? dueAt)
    {
        InitializeComponent();
        _level = level;
        ShowActivated = _level == ReminderLevel.Ultra;
        if (ShowActivated)
        {
            FocusManager.SetFocusedElement(this, SnoozeButton);
        }
        var (levelLabel, foreground, background) = _level switch
        {
            ReminderLevel.Weak => ("弱提醒", "TextSecondaryBrush", "MutedSurfaceBrush"),
            ReminderLevel.Normal => ("普通提醒", "TextSecondaryBrush", "MutedSurfaceBrush"),
            ReminderLevel.Ultra => ("超强提醒", "DangerBrush", "DangerSurfaceBrush"),
            _ => ("强提醒", "WarningBrush", "WarningSurfaceBrush")
        };
        LevelText.Text = $"{levelLabel} · {itemType}";
        LevelText.SetResourceReference(TextBlock.ForegroundProperty, foreground);
        LevelBadge.SetResourceReference(Border.BackgroundProperty, background);
        SignalBar.SetResourceReference(Border.BackgroundProperty, foreground);
        TitleText.Text = string.IsNullOrWhiteSpace(title) ? $"{itemType}提醒" : title;
        PreviewText.Text = string.IsNullOrWhiteSpace(preview) ? $"这项{itemType}设置了提醒。" : preview;
        if (dueAt is { } due)
        {
            DueText.Text = $"到期时间 {due.LocalDateTime:yyyy-MM-dd HH:mm:ss}";
            DueText.Visibility = Visibility.Visible;
        }
        Tag = materialEnabled;
    }

    public event Action<ReminderWindow, DateTimeOffset>? SnoozeRequested;

    public event Action<ReminderWindow>? DismissRequested;

    public event Action<ReminderWindow>? CompleteRequested;

    public void CloseWithoutAction()
    {
        _handled = true;
        Close();
    }

    internal ContextMenu OpenSnoozeMenuForVisualQa()
    {
        var menu = SnoozeButton.ContextMenu ?? throw new InvalidOperationException("视觉测试未找到稍后提醒菜单。");
        menu.PlacementTarget = SnoozeButton;
        menu.IsOpen = true;
        return menu;
    }

    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        if (!NativeMethods.ApplyBackdrop(this, FrameBorder, Tag is true && !SystemParameters.HighContrast).Applied)
        {
            SetResourceReference(BackgroundProperty, "CanvasBrush");
            FrameBorder.SetResourceReference(Border.BackgroundProperty, "CanvasBrush");
        }
        if (_level == ReminderLevel.Ultra)
        {
            NativeMethods.TryActivate(this);
        }
        else
        {
            NativeMethods.ShowWithoutActivation(this, PinMode.AlwaysOnTop);
        }
    }

    private void Window_ContentRendered(object? sender, EventArgs e)
    {
        if (_presented)
        {
            return;
        }
        _presented = true;
        if (FrameBorder.Child is FrameworkElement content) UiMotion.SlideIn(content, 7, 245);
        if (_level is ReminderLevel.Strong or ReminderLevel.Ultra)
        {
            UiMotion.FadeIn(SignalBar, 160);
        }
        if (_level == ReminderLevel.Ultra && IsActive && !IsKeyboardFocusWithin)
        {
            SnoozeButton.Focus();
        }
    }

    private void SnoozeMenu_Click(object sender, RoutedEventArgs e)
    {
        if (SnoozeButton.ContextMenu is not { } menu) return;
        menu.PlacementTarget = SnoozeButton;
        menu.IsOpen = true;
    }

    private void SnoozeMenu_Closed(object sender, RoutedEventArgs e)
    {
        if (!_handled && IsActive)
        {
            SnoozeButton.Focus();
        }
    }

    private void SnoozePreset_ToolTipOpening(object sender, ToolTipEventArgs e)
    {
        if (sender is MenuItem { Tag: string value } && Enum.TryParse<SnoozePreset>(value, out var preset))
        {
            ((MenuItem)sender).ToolTip = $"设置为 {SnoozePlanner.GetDue(preset, DateTimeOffset.Now).LocalDateTime:yyyy-MM-dd HH:mm:ss}";
        }
    }

    private void SnoozePreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string value } ||
            !Enum.TryParse<SnoozePreset>(value, out var preset))
        {
            return;
        }

        _handled = true;
        SnoozeRequested?.Invoke(this, SnoozePlanner.GetDue(preset, DateTimeOffset.Now));
        Close();
    }

    private void Dismiss_Click(object sender, RoutedEventArgs e)
    {
        _handled = true;
        DismissRequested?.Invoke(this);
        Close();
    }

    private void Complete_Click(object sender, RoutedEventArgs e)
    {
        _handled = true;
        CompleteRequested?.Invoke(this);
        Close();
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_handled)
        {
            _handled = true;
            DismissRequested?.Invoke(this);
        }
    }
}
