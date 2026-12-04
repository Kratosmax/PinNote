using System.IO;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using PinNote.Core.Models;
using PinNote.Core.Reminders;
using PinNote.Infrastructure;

namespace PinNote.Windows;

public sealed partial class NoteWindow : Window
{
    private readonly NoteDocument _note;
    private readonly Func<bool> _materialEnabled;
    private readonly Func<IReadOnlyList<string>> _favoriteTextColors;
    private readonly ReminderTimeEditor _reminderTimeEditor;
    private bool _initializing = true;
    private bool _suppressSelectionAnimation;
    private bool _allowClose;
    private bool _suppressEditorPersistence;
    private ReminderLevel? _signalLevel;
    private bool _reminderOpen;
    private bool _reminderClosing;
    private IInputElement? _reminderReturnFocus;
    private bool _restorePaletteFocus;
    private FlowDocument? _markdownSource;
    private TextPointer? _markdownSelectionStart;
    private TextPointer? _markdownSelectionEnd;

    public NoteWindow(NoteDocument note, Func<bool> materialEnabled, Func<IReadOnlyList<string>> favoriteTextColors)
    {
        InitializeComponent();
        _note = note;
        _materialEnabled = materialEnabled;
        _favoriteTextColors = favoriteTextColors;
        if (Environment.GetEnvironmentVariable("PINNOTE_VISUAL_QA") == "1")
        {
            ShowInTaskbar = true;
        }

        _reminderTimeEditor = new ReminderTimeEditor(DateTime.Now);
        _reminderTimeEditor.ValueChanged += TimeSelection_Changed;
        TimePickerSurface.Child = _reminderTimeEditor;
        UiMotion.PreferencesChanged += MotionPreferenceChanged;
        Closed += (_, _) => UiMotion.PreferencesChanged -= MotionPreferenceChanged;
        LoadFromModel();
        RefreshFavoriteTextColors();
        _initializing = false;
    }

    public NoteDocument Note => _note;

    public event Action<NoteWindow>? Changed;

    public event Action<NoteWindow>? ReminderChanged;

    public event Action<NoteWindow>? NewRequested;
    internal event Action<NoteWindow>? OpenManagerRequested;

    public event Action<NoteWindow>? DeleteRequested;

    public event Action<NoteWindow>? DuplicateRequested;

    public event Action<NoteWindow>? HideRequested;

    public event Action<string>? FavoriteTextColorAdded;

    private void LoadFromModel()
    {
        TitleBox.Text = _note.Title;
        Left = _note.Left;
        Top = _note.Top;
        Width = Math.Max(_note.Width, MinWidth);
        Height = Math.Max(_note.Height, MinHeight);
        _ = new SmallWindowWorkArea(this, 280, 280);
        ApplyPinMode();

        if (!string.IsNullOrWhiteSpace(_note.RtfContent))
        {
            try
            {
                var range = new TextRange(Editor.Document.ContentStart, Editor.Document.ContentEnd);
                byte[] bytes;
                try
                {
                    bytes = Convert.FromBase64String(_note.RtfContent);
                }
                catch (FormatException)
                {
                    bytes = Encoding.UTF8.GetBytes(_note.RtfContent);
                }
                using var stream = new MemoryStream(bytes);
                range.Load(stream, DataFormats.Rtf);
            }
            catch (ArgumentException)
            {
                Editor.Document.Blocks.Clear();
                Editor.Document.Blocks.Add(new Paragraph(new Run(_note.RtfContent)));
            }
        }

        PopulateReminderEditor();
        RefreshReminderStatus();
    }

    private void PopulateReminderEditor()
    {
        _suppressSelectionAnimation = true;
        try
        {
            _reminderTimeEditor.SetValue(_note.ReminderAt?.LocalDateTime ?? DateTime.Now.AddHours(1));
            LevelWeak.IsChecked = _note.ReminderLevel == ReminderLevel.Weak;
            LevelNormal.IsChecked = _note.ReminderLevel == ReminderLevel.Normal;
            LevelStrong.IsChecked = _note.ReminderLevel == ReminderLevel.Strong;
            LevelUltra.IsChecked = _note.ReminderLevel == ReminderLevel.Ultra;
            RefreshReminderQuickActionTooltips();
        }
        finally
        {
            _suppressSelectionAnimation = false;
        }
    }

    public string GetPlainText()
    {
        var document = _markdownSource ?? Editor.Document;
        var range = new TextRange(document.ContentStart, document.ContentEnd);
        return range.Text.ReplaceLineEndings("\n").TrimEnd('\r', '\n');
    }

    public void ShowFromTray(bool activate)
    {
        if (!IsVisible && !activate)
        {
            ShowActivated = false;
            Show();
            ShowActivated = true;
        }
        else
        {
            Show();
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        if (activate)
        {
            Activate();
        }
    }

    internal BackdropResult MaterialResult { get; private set; } = new(false, null, null);

    public void RefreshMaterial() =>
        MaterialResult = NativeMethods.ApplyBackdrop(this, FrameBorder, _materialEnabled(), surfaceTintAlpha: 36);

    public void AllowCloseAndClose()
    {
        _allowClose = true;
        Close();
    }

    public void CaptureGeometry()
    {
        if (WindowState != WindowState.Normal)
        {
            return;
        }
        _note.Left = Left;
        _note.Top = Top;
        _note.Width = Math.Max(Width, 300);
        _note.Height = Math.Max(Height, 360);
    }

    public void ApplyReminderSignal(ReminderLevel level)
    {
        if (_signalLevel == level) return;
        _signalLevel = level;
        SetStaticReminderVisual();
        if (level is ReminderLevel.Strong or ReminderLevel.Ultra) UiMotion.FadeIn(ReminderSignalStripe, 160);
    }

    public void StopReminderSignal()
    {
        _signalLevel = null;
        ReminderSignalStripe.BeginAnimation(OpacityProperty, null);
        SetStaticReminderVisual();
    }

    public void RefreshReminderStatus()
    {
        if (_note.ReminderAt is not { } due)
        {
            ReminderStatus.Text = "未设置提醒";
            SetStaticReminderVisual();
            return;
        }

        var level = LevelLabel(_note.ReminderLevel);
        if (_note.IsOverdue(DateTimeOffset.Now))
        {
            ReminderStatus.Text = $"已逾期 · {due.LocalDateTime:MM-dd HH:mm:ss} · {level}";
        }
        else
        {
            ReminderStatus.Text = $"{due.LocalDateTime:MM-dd HH:mm:ss} · {level}";
        }
        SetStaticReminderVisual();
    }

    public void SetSaveError(bool hasError) => SaveStatus.Text = hasError ? "保存失败" : string.Empty;

    internal void ConfigureVisualTest(string title, string body, bool showReminderEditor)
    {
        EndMarkdownPreview();
        TitleBox.Text = title;
        Editor.Document.Blocks.Clear();
        Editor.Document.Blocks.Add(new Paragraph(new Run(body)));
        ShowReminderEditorForQa(showReminderEditor);
        if (showReminderEditor)
        {
            PopulateReminderEditor();
        }
    }

    private void SetStaticReminderVisual()
    {
        var level = _signalLevel ?? (_note.IsOverdue(DateTimeOffset.Now) ? _note.ReminderLevel : (ReminderLevel?)null);
        ReminderSignalStripe.Visibility = level.HasValue ? Visibility.Visible : Visibility.Collapsed;
        ReminderSignalStripe.SetResourceReference(Border.BackgroundProperty, ReminderBrushKey(level));
    }

    internal static string ReminderBrushKey(ReminderLevel? level) => level switch
    {
        ReminderLevel.Weak => "TextSecondaryBrush",
        ReminderLevel.Normal => "PrimaryBrush",
        ReminderLevel.Strong => "WarningBrush",
        ReminderLevel.Ultra => "DangerBrush",
        _ => "DividerBrush"
    };

    private static bool MotionEnabled => UiMotion.Enabled;
    private void ApplyPinMode()
    {
        Topmost = _note.PinMode == PinMode.AlwaysOnTop;
        PinButton.Tag = Topmost ? "Active" : null;
        PinButton.ToolTip = Topmost ? "已全局置顶，点击切换到桌面模式" : "桌面模式，点击全局置顶";
        AutomationProperties.SetItemStatus(PinButton, Topmost ? "全局置顶" : "桌面模式");
    }

    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        RefreshMaterial();
        NativeMethods.InstallMessageHook(
            this,
            () => ((App)Application.Current).ShowManager(),
            () => ((App)Application.Current).RefreshRemindersForSystemChange());
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        UpdateWorkspaceLayout();
        RefreshReminderStatus();
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_allowClose)
        {
            return;
        }

        e.Cancel = true;
        Hide();
    }

    private void Window_GeometryChanged(object? sender, EventArgs e)
    {
        if (_initializing || WindowState != WindowState.Normal)
        {
            return;
        }

        CaptureGeometry();
        Changed?.Invoke(this);
    }

    private void DragGrip_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            e.Handled = true;
            DragMove();
        }
    }

    private void DragGrip_MouseRightButtonUp(object sender, MouseButtonEventArgs e) =>
        SystemCommands.ShowSystemMenu(this, PointToScreen(e.GetPosition(this)));

    private void More_Click(object sender, RoutedEventArgs e)
    {
        var menu = MoreButton.ContextMenu;
        menu.PlacementTarget = MoreButton;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.System && e.SystemKey == Key.Space)
        {
            SystemCommands.ShowSystemMenu(this, DragGrip.PointToScreen(new Point(0, DragGrip.ActualHeight)));
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && _reminderOpen && !TextColorPopup.IsOpen)
        {
            SetReminderEditorOpen(false);
            e.Handled = true;
        }
    }

    private void NewNote_Click(object sender, RoutedEventArgs e) => NewRequested?.Invoke(this);

    private void DuplicateNote_Click(object sender, RoutedEventArgs e) => DuplicateRequested?.Invoke(this);

    private void HideNote_Click(object sender, RoutedEventArgs e) => HideRequested?.Invoke(this);
    private void OpenManager_Click(object sender, RoutedEventArgs e) => OpenManagerRequested?.Invoke(this);

    private void PinButton_Click(object sender, RoutedEventArgs e)
    {
        _note.PinMode = _note.PinMode == PinMode.Desktop ? PinMode.AlwaysOnTop : PinMode.Desktop;
        ApplyPinMode();
        Changed?.Invoke(this);
    }

    private void ToggleReminderPanel_Click(object sender, RoutedEventArgs e) => SetReminderEditorOpen(!_reminderOpen);

    private void SetReminderEditorOpen(bool open)
    {
        TextColorPopup.IsOpen = false;
        var visible = ReminderPanel.Visibility == Visibility.Visible;
        var opacity = visible ? ReminderPanel.Opacity : 0;
        var offset = visible ? ReminderOffset.Y : 4;
        var reopening = _reminderClosing;
        _reminderOpen = open;
        UpdateReminderButtonState();
        _reminderClosing = !open && visible;
        ReminderPanel.BeginAnimation(OpacityProperty, null);
        ReminderOffset.BeginAnimation(TranslateTransform.YProperty, null);
        ReminderPanel.IsEnabled = open;
        ReminderPanel.IsHitTestVisible = open;

        if (open)
        {
            if (!reopening)
            {
                _reminderReturnFocus = Keyboard.FocusedElement;
                PopulateReminderEditor();
                ReminderError.Visibility = Visibility.Collapsed;
                ReminderScroll.ScrollToTop();
            }

            ReminderPanel.Visibility = Visibility.Visible;
            UpdateWorkspaceLayout();
            CloseReminderButton.Focus();
        }
        else
        {
            WritingSurface.Visibility = Visibility.Visible;
            if (_reminderReturnFocus is UIElement { IsVisible: true } previous)
                previous.Focus();
            else
                ReminderButton.Focus();
        }

        if (!MotionEnabled)
        {
            FinishReminderTransition();
            return;
        }

        var duration = open ? 160 : 90;
        var easing = open ? EasingMode.EaseOut : EasingMode.EaseIn;
        var fade = Fade(opacity, open ? 1 : 0, duration, easing);
        fade.Completed += (_, _) => FinishReminderTransition();
        ReminderPanel.BeginAnimation(OpacityProperty, fade);
        ReminderOffset.BeginAnimation(TranslateTransform.YProperty, Fade(offset, open ? 0 : 4, duration, easing));
    }

    private void FinishReminderTransition()
    {
        _reminderClosing = false;
        ReminderPanel.BeginAnimation(OpacityProperty, null);
        ReminderOffset.BeginAnimation(TranslateTransform.YProperty, null);
        ReminderPanel.Visibility = _reminderOpen ? Visibility.Visible : Visibility.Collapsed;
        UpdateWorkspaceLayout();
    }

    private void ShowReminderEditorForQa(bool visible)
    {
        _reminderOpen = visible;
        UpdateReminderButtonState();
        ReminderPanel.IsEnabled = visible;
        ReminderPanel.IsHitTestVisible = visible;
        FinishReminderTransition();
        if (visible) ReminderScroll.ScrollToTop();
    }

    private void Workspace_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateWorkspaceLayout();

    private void UpdateWorkspaceLayout()
    {
        if (!_reminderOpen)
        {
            WritingSurface.Visibility = Visibility.Visible;
            return;
        }

        var normalLimit = (Workspace.ActualHeight + 38) * 0.55 - 6;
        // Reserve room for the complete time editor, panel heading and fixed action bar.
        var requiredHeight = Workspace.ActualWidth < 350 ? 218 : 170;
        var fullEditor = normalLimit < requiredHeight || Workspace.ActualHeight - normalLimit < 145;
        WritingSurface.Visibility = fullEditor ? Visibility.Collapsed : Visibility.Visible;
        ReminderPanel.MaxHeight = Math.Max(0, fullEditor ? Workspace.ActualHeight - 6 : normalLimit);
    }

    private void UpdateReminderButtonState()
    {
        ReminderButton.Tag = _reminderOpen ? "Active" : null;
        ReminderButton.ToolTip = _reminderOpen ? "返回正文" : "设置提醒";
        AutomationProperties.SetName(ReminderButton, _reminderOpen ? "返回正文" : "设置提醒");
    }

    private static DoubleAnimation Fade(double from, double to, int duration, EasingMode mode) =>
        new(from, to, TimeSpan.FromMilliseconds(duration))
        {
            EasingFunction = new CubicEase { EasingMode = mode }
        };

    private void MotionPreferenceChanged()
    {
        if (UiMotion.Enabled) return;
        if (ReminderPanel.Visibility == Visibility.Visible) FinishReminderTransition();
        TimeSelectionFlash.BeginAnimation(OpacityProperty, null);
    }

    private void SetReminder_Click(object sender, RoutedEventArgs e)
    {
        if (!_reminderTimeEditor.TryGetValue(out var local))
        {
            ShowReminderError("请输入有效日期，小时 00–23，分和秒 00–59。");
            return;
        }

        DateTimeOffset due;
        try
        {
            due = new DateTimeOffset(local);
        }
        catch (ArgumentException)
        {
            ShowReminderError("提醒时间超出可用范围。");
            return;
        }

        ReminderStateMachine.Schedule(_note, due, SelectedReminderLevel());
        SetReminderEditorOpen(false);
        RefreshReminderStatus();
        ReminderChanged?.Invoke(this);
    }

    private void QuickReminder_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is not string value ||
            !Enum.TryParse<SnoozePreset>(value, out var preset))
        {
            return;
        }

        var due = SnoozePlanner.GetDue(preset, DateTimeOffset.Now);
        _suppressSelectionAnimation = true;
        try
        {
            _reminderTimeEditor.SetValue(due.LocalDateTime);
        }
        finally
        {
            _suppressSelectionAnimation = false;
        }
        RefreshReminderQuickActionTooltips();
        AnimateTimeSelection();
    }

    private void QuickReminder_ToolTipOpening(object sender, ToolTipEventArgs e)
    {
        if (sender is Button { Tag: string value } && Enum.TryParse<SnoozePreset>(value, out var preset))
        {
            ((Button)sender).ToolTip = $"设置为 {SnoozePlanner.GetDue(preset, DateTimeOffset.Now).LocalDateTime:yyyy-MM-dd HH:mm:ss}";
        }
    }

    private void RefreshReminderQuickActionTooltips()
    {
        var now = DateTimeOffset.Now;
        foreach (var button in ReminderQuickActions.Children.OfType<Button>())
        {
            if (button.Tag is string value && Enum.TryParse<SnoozePreset>(value, out var preset))
            {
                button.ToolTip = $"设置为 {SnoozePlanner.GetDue(preset, now).LocalDateTime:yyyy-MM-dd HH:mm:ss}";
            }
        }
    }

    private ReminderLevel SelectedReminderLevel()
    {
        if (LevelWeak.IsChecked == true) return ReminderLevel.Weak;
        if (LevelStrong.IsChecked == true) return ReminderLevel.Strong;
        if (LevelUltra.IsChecked == true) return ReminderLevel.Ultra;
        return ReminderLevel.Normal;
    }

    private void ClearReminder_Click(object sender, RoutedEventArgs e)
    {
        ReminderStateMachine.Complete(_note);
        SetReminderEditorOpen(false);
        StopReminderSignal();
        RefreshReminderStatus();
        ReminderChanged?.Invoke(this);
    }

    private void DeleteNote_Click(object sender, RoutedEventArgs e)
    {
        var result = MessageBox.Show(this, "删除后会移入回收站。确定删除这张便签吗？", "删除便签", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (result == MessageBoxResult.Yes)
        {
            DeleteRequested?.Invoke(this);
        }
    }

    internal void ConfigureMarkdownVisualTest()
    {
        EndMarkdownPreview();
        Editor.Document.Blocks.Clear();
        Editor.Document.Blocks.Add(new Paragraph(new Run("# 发布清单\n\n- **安装包**\n- 自动更新\n\n## 验证结果")));
        ShowReminderEditorForQa(false);
        BeginMarkdownPreview();
    }

    private void Markdown_Click(object sender, RoutedEventArgs e)
    {
        if (_markdownSource is null) BeginMarkdownPreview();
        else EndMarkdownPreview();
        UiMotion.FadeIn(Editor, 140);
    }

    private void BeginMarkdownPreview()
    {
        var preview = RenderMarkdown(GetPlainText());
        _markdownSource = Editor.Document;
        _markdownSelectionStart = Editor.Selection.Start;
        _markdownSelectionEnd = Editor.Selection.End;
        _suppressEditorPersistence = true;
        try
        {
            Editor.IsReadOnly = true;
            Editor.Document = preview;
            MarkdownButton.IsChecked = true;
            MarkdownButton.Content = "返回编辑";
            MarkdownButton.ToolTip = "返回正文编辑";
            FormattingTools.IsEnabled = false;
        }
        finally
        {
            _suppressEditorPersistence = false;
        }
    }

    private void EndMarkdownPreview()
    {
        if (_markdownSource is not { } source) return;
        _suppressEditorPersistence = true;
        try
        {
            Editor.Document = source;
            Editor.IsReadOnly = false;
            if (_markdownSelectionStart is { } start && _markdownSelectionEnd is { } end)
                Editor.Selection.Select(start, end);
            MarkdownButton.IsChecked = false;
            MarkdownButton.Content = "Markdown";
            MarkdownButton.ToolTip = "预览 Markdown";
            FormattingTools.IsEnabled = true;
        }
        finally
        {
            _markdownSource = null;
            _markdownSelectionStart = null;
            _markdownSelectionEnd = null;
            _suppressEditorPersistence = false;
        }
    }

    private static FlowDocument RenderMarkdown(string markdown)
    {
        var document = new FlowDocument { PagePadding = new Thickness(4) };
        foreach (var raw in markdown.ReplaceLineEndings("\n").Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.StartsWith("# ", StringComparison.Ordinal)) document.Blocks.Add(new Paragraph(ParseInline(line[2..])) { FontSize = 22, FontWeight = FontWeights.Bold });
            else if (line.StartsWith("## ", StringComparison.Ordinal)) document.Blocks.Add(new Paragraph(ParseInline(line[3..])) { FontSize = 19, FontWeight = FontWeights.SemiBold });
            else if (line.StartsWith("### ", StringComparison.Ordinal)) document.Blocks.Add(new Paragraph(ParseInline(line[4..])) { FontSize = 17, FontWeight = FontWeights.SemiBold });
            else if (line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal)) document.Blocks.Add(new Paragraph(ParseInline("• " + line[2..])) { Margin = new Thickness(12, 2, 0, 2) });
            else document.Blocks.Add(new Paragraph(ParseInline(line)));
        }
        return document;
    }

    private static Inline ParseInline(string text)
    {
        var span = new Span();
        var index = 0;
        while (index < text.Length)
        {
            var start = text.IndexOf("**", index, StringComparison.Ordinal);
            if (start < 0) { span.Inlines.Add(new Run(text[index..])); break; }
            if (start > index) span.Inlines.Add(new Run(text[index..start]));
            var end = text.IndexOf("**", start + 2, StringComparison.Ordinal);
            if (end < 0) { span.Inlines.Add(new Run(text[start..])); break; }
            span.Inlines.Add(new Bold(new Run(text[(start + 2)..end])));
            index = end + 2;
        }
        return span;
    }
    private void TitleBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_initializing)
        {
            return;
        }

        _note.Title = TitleBox.Text;
        Changed?.Invoke(this);
    }

    private void Editor_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_initializing || _suppressEditorPersistence)
        {
            return;
        }

        var range = new TextRange(Editor.Document.ContentStart, Editor.Document.ContentEnd);
        using var stream = new MemoryStream();
        range.Save(stream, DataFormats.Rtf);
        _note.RtfContent = Convert.ToBase64String(stream.ToArray());
        Changed?.Invoke(this);
    }

    private void Editor_SelectionChanged(object sender, RoutedEventArgs e)
    {
        BoldButton.IsChecked = HasSelectionValue(TextElement.FontWeightProperty, FontWeights.Bold);
        ItalicButton.IsChecked = HasSelectionValue(TextElement.FontStyleProperty, FontStyles.Italic);
        UnderlineButton.IsChecked = HasUnderline();
    }

    private bool HasUnderline()
    {
        if (Editor.Selection.GetPropertyValue(Inline.TextDecorationsProperty) is not TextDecorationCollection decorations)
        {
            return false;
        }
        return decorations.Any(decoration => decoration.Location == TextDecorationLocation.Underline);
    }
    private bool HasSelectionValue(DependencyProperty property, object expected)
    {
        var value = Editor.Selection.GetPropertyValue(property);
        return value != DependencyProperty.UnsetValue && Equals(value, expected);
    }

    private void Bold_Click(object sender, RoutedEventArgs e) => EditingCommands.ToggleBold.Execute(null, Editor);

    private void Italic_Click(object sender, RoutedEventArgs e) => EditingCommands.ToggleItalic.Execute(null, Editor);

    private void Underline_Click(object sender, RoutedEventArgs e) => EditingCommands.ToggleUnderline.Execute(null, Editor);

    private void InkDark_Click(object sender, RoutedEventArgs e) => ApplyInk(System.Windows.Media.Color.FromRgb(32, 36, 40));

    private void InkTeal_Click(object sender, RoutedEventArgs e) => ApplyInk(System.Windows.Media.Color.FromRgb(20, 125, 118));

    private void InkCoral_Click(object sender, RoutedEventArgs e) => ApplyInk(System.Windows.Media.Color.FromRgb(201, 91, 82));

    private void TextColorMenu_Click(object sender, RoutedEventArgs e)
    {
        RefreshFavoriteTextColors();
        if (TextColorPopup.IsOpen)
        {
            TextColorPopup.IsOpen = false;
            return;
        }

        _restorePaletteFocus = true;
        TextColorPopup.PlacementTarget = TextColorMenuButton;
        TextColorPopup.PopupAnimation = MotionEnabled ? PopupAnimation.Fade : PopupAnimation.None;
        TextColorPopup.IsOpen = true;
        Dispatcher.InvokeAsync(() => { if (TextColorPopup.IsOpen) PaletteFirstButton.Focus(); }, DispatcherPriority.Input);
    }

    private void ColorPalette_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        TextColorPopup.IsOpen = false;
        e.Handled = true;
    }

    private void TextColorPopup_Closed(object? sender, EventArgs e)
    {
        if (!_restorePaletteFocus) return;
        _restorePaletteFocus = false;
        if (IsActive && (Keyboard.FocusedElement is null || !IsKeyboardFocusWithin))
            TextColorMenuButton.Focus();
    }

    private void ChooseTextColor_Click(object sender, RoutedEventArgs e) => ChooseTextColor();

    private void ChooseTextColor()
    {
        using var dialog = new System.Windows.Forms.ColorDialog
        {
            AllowFullOpen = true,
            AnyColor = true,
            FullOpen = true,
            SolidColorOnly = true
        };
        var owner = new Win32DialogOwner(new System.Windows.Interop.WindowInteropHelper(this).Handle);
        if (dialog.ShowDialog(owner) != System.Windows.Forms.DialogResult.OK)
        {
            return;
        }

        var color = System.Windows.Media.Color.FromRgb(dialog.Color.R, dialog.Color.G, dialog.Color.B);
        ApplyInk(color);
        FavoriteTextColorAdded?.Invoke($"#{color.R:X2}{color.G:X2}{color.B:X2}");
        RefreshFavoriteTextColors();
        TextColorPopup.IsOpen = false;
    }

    public void RefreshFavoriteTextColors()
    {
        FavoriteColorPanel.Children.Clear();
        var colors = _favoriteTextColors();
        for (var index = 0; index < 3; index++)
        {
            var button = new Button
            {
                Width = 40,
                Height = 32,
                Margin = new Thickness(2),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand
            };
            if (index < colors.Count &&
                System.Windows.Media.ColorConverter.ConvertFromString(colors[index]) is System.Windows.Media.Color color)
            {
                button.Background = new SolidColorBrush(color);
                button.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(70, color.R, color.G, color.B));
                button.Tag = color;
                button.ToolTip = $"常用颜色 {colors[index]}";
                button.Click += FavoriteTextColor_Click;
            }
            else
            {
                button.Background = Brushes.Transparent;
                button.BorderBrush = (Brush)FindResource("BorderBrush");
                button.Content = "+";
                button.FontSize = 18;
                button.Foreground = (Brush)FindResource("TextSecondaryBrush");
                button.ToolTip = $"添加常用颜色 {index + 1}";
                button.Click += ChooseTextColor_Click;
            }
            AutomationProperties.SetName(button, (string)button.ToolTip);
            FavoriteColorPanel.Children.Add(button);
        }
    }

    private void FavoriteTextColor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: System.Windows.Media.Color color })
        {
            ApplyInk(color);
            TextColorPopup.IsOpen = false;
        }
    }

    private void TimeSelection_Changed(object? sender, EventArgs e)
    {
        if (_initializing || _suppressSelectionAnimation || TimePickerSurface is null)
        {
            return;
        }

        AnimateTimeSelection();
    }

    private void ShowReminderError(string message)
    {
        ReminderError.Text = message;
        ReminderError.Visibility = Visibility.Visible;
        ReminderError.BringIntoView();
    }

    private void AnimateTimeSelection()
    {
        ReminderError.Visibility = Visibility.Collapsed;
        TimeSelectionFlash.BeginAnimation(OpacityProperty, null);
        if (!MotionEnabled || !_reminderOpen) return;

        var fade = Fade(0.22, 0, 110, EasingMode.EaseOut);
        fade.FillBehavior = FillBehavior.Stop;
        fade.Completed += (_, _) => TimeSelectionFlash.BeginAnimation(OpacityProperty, null);
        TimeSelectionFlash.BeginAnimation(OpacityProperty, fade);
    }

    internal void OpenTextColorPaletteForVisualTest()
    {
        RefreshFavoriteTextColors();
        TextColorPopup.PlacementTarget = TextColorMenuButton.IsVisible ? TextColorMenuButton : MoreButton;
        TextColorPopup.IsOpen = true;
    }

    internal void CloseTextColorPaletteForVisualTest() => TextColorPopup.IsOpen = false;

    internal FrameworkElement TextColorPaletteVisualForTest => (FrameworkElement)TextColorPopup.Child;

    internal void ConfigurePreciseReminderForVisualTest()
    {
        ShowReminderEditorForQa(true);
        _suppressSelectionAnimation = true;
        try
        {
            var date = _reminderTimeEditor.TryGetValue(out var value) ? value.Date : DateTime.Today;
            _reminderTimeEditor.SetValue(date.AddHours(14).AddMinutes(37).AddSeconds(42));
            LevelStrong.IsChecked = true;
        }
        finally
        {
            _suppressSelectionAnimation = false;
        }
    }

    internal ToolTip OpenReminderTooltipForVisualTest()
    {
        LevelUltra.BringIntoView();
        UpdateLayout();
        var tooltip = new ToolTip
        {
            Content = LevelUltra.ToolTip,
            PlacementTarget = LevelUltra,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Top,
            IsOpen = true
        };
        return tooltip;
    }

    private void ApplyInk(System.Windows.Media.Color color)
    {
        _restorePaletteFocus = false;
        TextColorPopup.IsOpen = false;
        Editor.Selection.ApplyPropertyValue(TextElement.ForegroundProperty, new SolidColorBrush(color));
        Editor.Focus();
    }

    private static string LevelLabel(ReminderLevel level) => level switch
    {
        ReminderLevel.Weak => "弱提醒",
        ReminderLevel.Normal => "普通提醒",
        ReminderLevel.Strong => "强提醒",
        ReminderLevel.Ultra => "超强提醒",
        _ => "提醒"
    };

    private sealed class Win32DialogOwner(nint handle) : System.Windows.Forms.IWin32Window
    {
        public nint Handle { get; } = handle;
    }

}


internal sealed class SmallWindowWorkArea
{
    private readonly Window _window;
    private readonly double _normalWidth;
    private readonly double _normalHeight;
    private readonly double _emergencyWidth;
    private readonly double _emergencyHeight;
    private Rect _lastArea;
    private bool _fitQueued;

    internal SmallWindowWorkArea(Window window, double emergencyWidth, double emergencyHeight)
    {
        _window = window;
        _normalWidth = window.MinWidth;
        _normalHeight = window.MinHeight;
        _emergencyWidth = emergencyWidth;
        _emergencyHeight = emergencyHeight;
        window.SourceInitialized += (_, _) => QueueFit();
        window.DpiChanged += (_, _) => QueueFit();
        window.LocationChanged += (_, _) =>
        {
            if (NativeMethods.WorkAreaFor(_window) != _lastArea) QueueFit();
        };
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += DisplaySettingsChanged;
        SystemParameters.StaticPropertyChanged += SystemParametersChanged;
        window.Closed += (_, _) =>
        {
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= DisplaySettingsChanged;
            SystemParameters.StaticPropertyChanged -= SystemParametersChanged;
        };
        Fit();
    }

    private void DisplaySettingsChanged(object? sender, EventArgs e) => QueueFit();

    private void SystemParametersChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.WorkArea)) QueueFit();
    }

    private void QueueFit()
    {
        if (!_window.Dispatcher.CheckAccess())
        {
            _window.Dispatcher.InvokeAsync(QueueFit);
            return;
        }
        if (_fitQueued) return;
        _fitQueued = true;
        _window.Dispatcher.InvokeAsync(Fit, DispatcherPriority.Loaded);
    }

    private void Fit()
    {
        _fitQueued = false;
        if (_window.WindowState != WindowState.Normal) return;

        var area = NativeMethods.WorkAreaFor(_window);
        if (area.Width <= 0 || area.Height <= 0) return;
        _lastArea = area;

        _window.MinWidth = Math.Min(area.Width, area.Width < _normalWidth ? _emergencyWidth : _normalWidth);
        _window.MinHeight = Math.Min(area.Height, area.Height < _normalHeight ? _emergencyHeight : _normalHeight);
        _window.MaxWidth = area.Width;
        _window.MaxHeight = area.Height;
        var width = Math.Clamp(_window.Width, _window.MinWidth, area.Width);
        var height = Math.Clamp(_window.Height, _window.MinHeight, area.Height);
        _window.Left = Math.Clamp(_window.Left, area.Left, Math.Max(area.Left, area.Right - width));
        _window.Top = Math.Clamp(_window.Top, area.Top, Math.Max(area.Top, area.Bottom - height));
    }
}
