using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PinNote.Core.Models;

namespace PinNote.Windows;

public sealed class TodoCreationButton : Button
{
    private readonly Popup _menu;
    private readonly Border _surface;
    private readonly Button[] _choices;
    private readonly DispatcherTimer _closeTimer;
    private Window? _owner;

    public TodoCreationButton()
    {
        AutomationProperties.SetName(this, "添加待办、倒计时或闹钟");
        var panel = new StackPanel();
        KeyboardNavigation.SetTabNavigation(panel, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetDirectionalNavigation(panel, KeyboardNavigationMode.Cycle);
        _choices =
        [
            AddChoice(panel, TodoCreationKind.Todo, "\uE73A"),
            AddChoice(panel, TodoCreationKind.Countdown, "\uE916"),
            AddChoice(panel, TodoCreationKind.Alarm, "\uEA8F")
        ];
        _surface = new Border
        {
            Child = panel,
            MinWidth = 156,
            Padding = new Thickness(6),
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1)
        };
        _surface.SetResourceReference(Border.BackgroundProperty, "CardBrush");
        _surface.SetResourceReference(Border.BorderBrushProperty, "DividerBrush");
        _closeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        _closeTimer.Tick += (_, _) =>
        {
            _closeTimer.Stop();
            if (!IsMouseOver && !_surface.IsMouseOver && !_surface.IsKeyboardFocusWithin) CloseMenu();
        };
        _menu = new Popup
        {
            Child = _surface,
            PlacementTarget = this,
            Placement = PlacementMode.Custom,
            CustomPopupPlacementCallback = PlaceMenu,
            AllowsTransparency = true
        };
        _menu.Opened += (_, _) => UiMotion.SlideIn(_surface, 5, 185);
        MouseEnter += (_, _) => { _closeTimer.Stop(); _menu.IsOpen = true; };
        MouseLeave += (_, _) => _closeTimer.Start();
        _surface.MouseEnter += (_, _) => _closeTimer.Stop();
        _surface.MouseLeave += (_, _) => _closeTimer.Start();
        _surface.IsKeyboardFocusWithinChanged += (_, _) => _closeTimer.Start();
        _surface.PreviewKeyDown += Menu_PreviewKeyDown;
        IsVisibleChanged += (_, _) => { if (!IsVisible) CloseMenu(); };
        Loaded += (_, _) => AttachToOwner(Window.GetWindow(this));
        Unloaded += (_, _) => { AttachToOwner(null); CloseMenu(); };
    }

    public event Action<TodoCreationKind>? KindSelected;

    internal bool TryCloseMenu()
    {
        if (!_menu.IsOpen) return false;
        var restoreFocus = _surface.IsKeyboardFocusWithin;
        CloseMenu();
        if (restoreFocus) Focus();
        return true;
    }

    private static CustomPopupPlacement[] PlaceMenu(Size menu, Size target, Point offset) =>
    [
        new(new Point(target.Width - menu.Width, -menu.Height - 2), PopupPrimaryAxis.Horizontal),
        new(new Point(target.Width - menu.Width, target.Height + 2), PopupPrimaryAxis.Horizontal)
    ];

    protected override void OnClick()
    {
        _menu.IsOpen = true;
        _choices[0].Focus();
        base.OnClick();
    }

    private Button AddChoice(Panel panel, TodoCreationKind kind, string icon)
    {
        var label = TodoCreation.Label(kind);
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(new TextBlock
        {
            Text = icon,
            FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            Width = 22,
            VerticalAlignment = VerticalAlignment.Center
        });
        content.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button
        {
            Content = content,
            Padding = new Thickness(12, 0, 8, 0),
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 1, 0, 1)
        };
        button.SetResourceReference(StyleProperty, "QuietButtonStyle");
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) =>
        {
            CloseMenu();
            Focus();
            KindSelected?.Invoke(kind);
        };
        panel.Children.Add(button);
        return button;
    }

    private void Menu_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && TryCloseMenu()) e.Handled = true;
    }

    private void Owner_Deactivated(object? sender, EventArgs e) => CloseMenu();

    private void AttachToOwner(Window? owner)
    {
        if (_owner is not null) _owner.Deactivated -= Owner_Deactivated;
        _owner = owner;
        if (_owner is not null) _owner.Deactivated += Owner_Deactivated;
    }

    private void CloseMenu()
    {
        _menu.IsOpen = false;
        _closeTimer.Stop();
    }
}
