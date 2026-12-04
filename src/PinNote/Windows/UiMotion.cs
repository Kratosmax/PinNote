using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace PinNote.Windows;

internal static class UiMotion
{
    private static readonly Dictionary<(DependencyObject Target, DependencyProperty Property), Action> Active = [];
    private static bool _reduceMotion;

    public static readonly DependencyProperty PressedProperty = DependencyProperty.RegisterAttached(
        "Pressed", typeof(bool), typeof(UiMotion), new PropertyMetadata(false, OnPressedChanged));

    public static bool GetPressed(DependencyObject element) => (bool)element.GetValue(PressedProperty);
    public static void SetPressed(DependencyObject element, bool value) => element.SetValue(PressedProperty, value);

    internal static bool Enabled => !_reduceMotion && SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;
    internal static event Action? PreferencesChanged;

    internal static void UpdatePreference(bool reduceMotion)
    {
        _reduceMotion = reduceMotion;
        if (!Enabled)
        {
            foreach (var stop in Active.Values) stop();
            Active.Clear();
        }
        PreferencesChanged?.Invoke();
    }

    internal static void FadeIn(FrameworkElement element, int milliseconds = 140)
    {
        var key = (element, UIElement.OpacityProperty);
        var opacity = Active.ContainsKey(key) ? element.Opacity : element.Opacity * 0.72;
        Animate(element, UIElement.OpacityProperty, opacity,
            (double)element.GetAnimationBaseValue(UIElement.OpacityProperty), milliseconds,
            animation => element.BeginAnimation(UIElement.OpacityProperty, animation));
    }

    internal static void SlideIn(FrameworkElement element, double offset = 8, int milliseconds = 245, bool horizontal = false)
    {
        if (!Enabled) return;
        FadeIn(element, Math.Min(milliseconds, 200));
        if (element.RenderTransform == Transform.Identity)
            element.SetCurrentValue(UIElement.RenderTransformProperty, new TranslateTransform());
        if (element.RenderTransform is not TranslateTransform { IsFrozen: false } translate) return;

        var property = horizontal ? TranslateTransform.XProperty : TranslateTransform.YProperty;
        var from = Active.ContainsKey((translate, property)) ? (double)translate.GetValue(property) : offset;
        AnimateTransform(translate, property, from, (double)translate.GetAnimationBaseValue(property), milliseconds);
    }

    internal static void Move(TranslateTransform translate, double x, double y, int milliseconds = 285)
    {
        MoveAxis(translate, TranslateTransform.XProperty, x, milliseconds);
        MoveAxis(translate, TranslateTransform.YProperty, y, milliseconds);
    }

    private static void OnPressedChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not FrameworkElement element) return;
        if (element.RenderTransform == Transform.Identity)
        {
            element.RenderTransformOrigin = new Point(0.5, 0.5);
            element.RenderTransform = new ScaleTransform();
        }
        if (element.RenderTransform is not ScaleTransform { IsFrozen: false } scale) return;

        var pressed = args.NewValue is true;
        var size = pressed && Enabled ? 0.96 : 1;
        var milliseconds = pressed ? 95 : 210;
        MoveAxis(scale, ScaleTransform.ScaleXProperty, size, milliseconds);
        MoveAxis(scale, ScaleTransform.ScaleYProperty, size, milliseconds);
    }

    private static void MoveAxis(Animatable target, DependencyProperty property, double to, int milliseconds)
    {
        var from = (double)target.GetValue(property);
        target.SetCurrentValue(property, to);
        AnimateTransform(target, property, from, to, milliseconds);
    }

    private static void AnimateTransform(Animatable target, DependencyProperty property, double from, double to, int milliseconds) =>
        Animate(target, property, from, to, milliseconds, animation => target.BeginAnimation(property, animation));

    private static void Animate(DependencyObject target, DependencyProperty property, double from, double to,
        int milliseconds, Action<DoubleAnimation?> begin)
    {
        var key = (target, property);
        if (!Enabled || milliseconds <= 0 || Math.Abs(from - to) < 0.01)
        {
            if (Active.Remove(key)) begin(null);
            return;
        }

        Action stop = () =>
        {
            if (target is ScaleTransform scale) scale.SetCurrentValue(property, 1d);
            begin(null);
        };
        Active[key] = stop;
        var animation = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(milliseconds))
        {
            EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };
        animation.Completed += (_, _) =>
        {
            if (Active.TryGetValue(key, out var current) && ReferenceEquals(stop, current))
            {
                Active.Remove(key);
                begin(null);
            }
        };
        begin(animation);
    }
}
