using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PinNote.Core.Models;

namespace PinNote.Windows;

internal enum TodoQuickDelayAction
{
    EditReminder,
    OpenMenu
}

public sealed class TodoQuickDelayEventArgs : RoutedEventArgs
{
    internal TodoQuickDelayEventArgs(TodoQuickDelayAction action)
        : base(TodoRowActionButton.QuickDelayRequestedEvent)
    {
        Action = action;
    }

    internal TodoQuickDelayAction Action { get; }
    internal IReadOnlyList<int>? MenuPresets { get; set; }
    internal Action<int>? ApplyPreset { get; set; }
    internal Action? EditPresets { get; set; }
    internal Action? RefreshAfterApply { get; set; }

    protected override void InvokeEventHandler(Delegate genericHandler, object genericTarget) =>
        ((EventHandler<TodoQuickDelayEventArgs>)genericHandler)(genericTarget, this);
}

public sealed class TodoRowActionButton : Button
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(TodoCreationKind), typeof(TodoRowActionButton),
        new FrameworkPropertyMetadata(TodoCreationKind.Todo, OnKindChanged));

    public static readonly RoutedEvent QuickDelayRequestedEvent = EventManager.RegisterRoutedEvent(
        nameof(QuickDelayRequested), RoutingStrategy.Bubble, typeof(EventHandler<TodoQuickDelayEventArgs>),
        typeof(TodoRowActionButton));

    [ThreadStatic]
    private static DelayMenu? _menu;

    public TodoRowActionButton()
    {
        SetResourceReference(StyleProperty, "IconButtonStyle");
        UpdateAppearance();
        Unloaded += (_, _) => _menu?.Release(this);
        DataContextChanged += (_, _) => _menu?.Release(this);
        IsVisibleChanged += (_, _) => { if (!IsVisible) _menu?.Release(this); };
        IsEnabledChanged += (_, _) => { if (!IsEnabled) _menu?.Release(this); };
    }

    public TodoCreationKind Kind
    {
        get => (TodoCreationKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public event EventHandler<TodoQuickDelayEventArgs> QuickDelayRequested
    {
        add => AddHandler(QuickDelayRequestedEvent, value);
        remove => RemoveHandler(QuickDelayRequestedEvent, value);
    }

    private bool IsTimed => Kind is TodoCreationKind.Countdown or TodoCreationKind.Alarm;

    protected override void OnClick()
    {
        if (!IsTimed)
        {
            base.OnClick();
            return;
        }

        _menu?.Close();
        Request(TodoQuickDelayAction.EditReminder);
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        if (IsTimed && IsLoaded && IsEnabled)
            (_menu ??= new DelayMenu()).Hover(this);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _menu?.Leave(this);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (!e.Handled && IsTimed && e.Key == Key.Down && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            (_menu ??= new DelayMenu()).OpenFromKeyboard(this);
        }
    }

    private TodoQuickDelayEventArgs Request(TodoQuickDelayAction action)
    {
        var args = new TodoQuickDelayEventArgs(action);
        RaiseEvent(args);
        return args;
    }

    private static void OnKindChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        var button = (TodoRowActionButton)target;
        _menu?.Release(button);
        button.UpdateAppearance();
    }

    private void UpdateAppearance()
    {
        var (icon, name, hint) = Kind switch
        {
            TodoCreationKind.Countdown => ("\uE916", "设置倒计时", "点击设置提醒时间。悬停或按 ↓ 可快捷延期。"),
            TodoCreationKind.Alarm => ("\uEA8F", "设置闹钟", "点击设置提醒时间。悬停或按 ↓ 可快捷延期。"),
            _ => ("\uE710", "新增子待办", "新增子待办")
        };
        SetCurrentValue(ContentProperty, icon);
        SetCurrentValue(ToolTipProperty, hint);
        AutomationProperties.SetName(this, name);
        ToolTipService.SetInitialShowDelay(this, IsTimed ? 900 : 400);
    }

    private sealed class DelayMenu
    {
        private static readonly TimeSpan OpenDelay = TimeSpan.FromMilliseconds(320);
        private static readonly TimeSpan CloseDelay = TimeSpan.FromMilliseconds(240);

        private readonly Border _surface;
        private readonly Popup _popup;
        private readonly DispatcherTimer _timer;
        private readonly StackPanel _choices = new();
        private readonly ScrollViewer _scroll;
        private TodoRowActionButton? _target;
        private Window? _owner;
        private Rect _anchor;
        private bool _keyboardMode;

        public DelayMenu()
        {
            KeyboardNavigation.SetTabNavigation(_choices, KeyboardNavigationMode.Cycle);
            KeyboardNavigation.SetDirectionalNavigation(_choices, KeyboardNavigationMode.Cycle);
            _scroll = new ScrollViewer
            {
                Content = _choices,
                Focusable = false,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };

            _surface = new Border
            {
                Child = _scroll,
                MinWidth = 156,
                Padding = new Thickness(6),
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1)
            };
            _timer = new DispatcherTimer();
            _timer.Tick += OnTimer;
            _surface.SetResourceReference(Border.BackgroundProperty, "CardBrush");
            _surface.SetResourceReference(Border.BorderBrushProperty, "DividerBrush");
            _surface.MouseEnter += (_, _) => _timer.Stop();
            _surface.MouseLeave += (_, _) => StartTimer(CloseDelay);
            _surface.IsKeyboardFocusWithinChanged += (_, _) => StartTimer(CloseDelay);
            _surface.PreviewMouseDown += (_, _) => _keyboardMode = false;
            _surface.PreviewKeyDown += OnMenuKeyDown;
            _popup = new Popup
            {
                Child = _surface,
                Placement = PlacementMode.Custom,
                CustomPopupPlacementCallback = PlaceMenu,
                AllowsTransparency = true
            };
            _popup.Opened += (_, _) => UiMotion.SlideIn(_surface, -5, 185);
            _popup.Closed += (_, _) =>
            {
                if (_owner is not null && !_popup.IsOpen) Close();
            };
        }

        public void Hover(TodoRowActionButton target)
        {
            if (_popup.IsOpen && ReferenceEquals(_target, target))
            {
                _timer.Stop();
                return;
            }

            Track(target);
            StartTimer(OpenDelay);
        }

        public void Leave(TodoRowActionButton target)
        {
            if (_target != target) return;
            if (_popup.IsOpen) StartTimer(CloseDelay);
            else Close();
        }

        public void OpenFromKeyboard(TodoRowActionButton target)
        {
            if (_target != target || !_popup.IsOpen)
            {
                Track(target);
                _keyboardMode = true;
                Open();
            }

            if (!_popup.IsOpen) return;
            _keyboardMode = true;
            var first = (Button)_choices.Children[0];
            if (!first.Focus())
            {
                first.Dispatcher.InvokeAsync(() =>
                {
                    if (_popup.IsOpen && first.IsLoaded) first.Focus();
                }, DispatcherPriority.Input);
            }
        }

        public void Release(TodoRowActionButton target)
        {
            if (_target != target) return;
            if (!_popup.IsOpen) Close();
            else
            {
                _target = null;
                StartTimer(CloseDelay);
            }
        }

        private void Track(TodoRowActionButton target)
        {
            Close();
            _target = target;
            _owner = Window.GetWindow(target);
            if (_owner is not null)
            {
                _owner.Deactivated += OnOwnerDeactivated;
                _owner.IsVisibleChanged += OnOwnerVisibilityChanged;
                _owner.AddHandler(PreviewMouseDownEvent, new MouseButtonEventHandler(OnOwnerMouseDown), true);
            }
        }

        private void StartTimer(TimeSpan interval)
        {
            _timer.Stop();
            if (_target is null && !_popup.IsOpen) return;
            _timer.Interval = interval;
            _timer.Start();
        }

        private void OnTimer(object? sender, EventArgs e)
        {
            _timer.Stop();
            if (!_popup.IsOpen && _target?.IsMouseOver == true && Mouse.LeftButton == MouseButtonState.Released)
                Open();
            else if (_target?.IsMouseOver != true && !_surface.IsMouseOver &&
                !(_keyboardMode && _surface.IsKeyboardFocusWithin))
                Close();
        }

        private void Open()
        {
            _timer.Stop();
            if (_target is not { IsLoaded: true, IsVisible: true, IsEnabled: true } target || _owner is not { } owner)
            {
                Close();
                return;
            }

            var request = target.Request(TodoQuickDelayAction.OpenMenu);
            if (_target != target || request.MenuPresets is not { } presets ||
                request.ApplyPreset is not { } apply || request.EditPresets is not { } edit)
            {
                Close();
                return;
            }

            _anchor = target.TransformToAncestor(owner).TransformBounds(new Rect(target.RenderSize));
            _choices.Children.Clear();
            for (var index = 0; index < presets.Count; index++)
            {
                var slot = index;
                var label = TodoDialogs.FormatDuration(TimeSpan.FromSeconds(presets[slot]), target.Kind == TodoCreationKind.Countdown);
                AddChoice(label, () => apply(slot));
            }
            AddChoice("编辑快捷延期…", () =>
            {
                Close(restoreFocus: true);
                edit();
            });
            _scroll.MaxHeight = Math.Clamp(owner.ActualHeight - 20, 96, 280);
            _scroll.ScrollToTop();
            _popup.PlacementTarget = owner;
            _popup.IsOpen = true;
        }

        public void Close(bool restoreFocus = false)
        {
            var target = _target;
            var owner = _owner;
            _target = null;
            _owner = null;
            _keyboardMode = false;
            _timer.Stop();
            _popup.IsOpen = false;
            _popup.PlacementTarget = null;
            _choices.Children.Clear();
            if (owner is not null)
            {
                owner.Deactivated -= OnOwnerDeactivated;
                owner.IsVisibleChanged -= OnOwnerVisibilityChanged;
                owner.RemoveHandler(PreviewMouseDownEvent, new MouseButtonEventHandler(OnOwnerMouseDown));
            }
            if (restoreFocus)
            {
                if (target is { IsLoaded: true, IsVisible: true, IsEnabled: true }) target.Focus();
                else owner?.Focus();
            }
        }

        private void AddChoice(string label, Action action)
        {
            var button = new Button
            {
                Margin = new Thickness(0, 1, 0, 1),
                Padding = new Thickness(12, 0, 8, 0),
                HorizontalContentAlignment = HorizontalAlignment.Left,
                FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"),
                Content = label
            };
            button.SetResourceReference(StyleProperty, "QuietButtonStyle");
            button.Click += (_, _) => action();
            button.GotKeyboardFocus += (_, _) => button.BringIntoView();
            _choices.Children.Add(button);
        }

        private void OnMenuKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                Close(restoreFocus: true);
                e.Handled = true;
            }
            else if (e.Key is Key.Up or Key.Down or Key.Tab or Key.Enter or Key.Space)
                _keyboardMode = true;
        }

        private void OnOwnerDeactivated(object? sender, EventArgs e) => Close();

        private void OnOwnerVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (e.NewValue is false) Close();
        }

        private void OnOwnerMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is Visual source && (ReferenceEquals(source, _surface) || _surface.IsAncestorOf(source)))
                return;

            Close();
        }

        private CustomPopupPlacement[] PlaceMenu(Size menu, Size target, Point offset) =>
        [
            new(new Point(_anchor.Right - menu.Width, _anchor.Bottom + 2), PopupPrimaryAxis.Horizontal),
            new(new Point(_anchor.Right - menu.Width, _anchor.Top - menu.Height - 2), PopupPrimaryAxis.Horizontal)
        ];
    }
}
