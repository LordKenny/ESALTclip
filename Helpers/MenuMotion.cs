using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace ClipForge;

// Motion uses a single render-transform channel per interaction; no layout or polling.
public static class MenuMotion
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(MenuMotion), new FrameworkPropertyMetadata(false,
            FrameworkPropertyMetadataOptions.Inherits, OnEnabledChanged));
    public static bool GetEnabled(DependencyObject target) => (bool)target.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject target, bool value) => target.SetValue(EnabledProperty, value);

    public static readonly DependencyProperty InteractiveProperty = DependencyProperty.RegisterAttached(
        "Interactive", typeof(bool), typeof(MenuMotion), new PropertyMetadata(false, OnInteractiveChanged));
    public static bool GetInteractive(DependencyObject target) => (bool)target.GetValue(InteractiveProperty);
    public static void SetInteractive(DependencyObject target, bool value) => target.SetValue(InteractiveProperty, value);

    private sealed class State
    {
        public required FrameworkElement Content { get; init; }
        public required TranslateTransform Slide { get; init; }
        public double Target;
        public int Generation;
    }
    private static readonly ConditionalWeakTable<Control, State> States = new();
    private static readonly CubicEase Ease = CreateEase();
    private static CubicEase CreateEase()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        ease.Freeze();
        return ease;
    }

    private static bool IsNav(Control c) => c is Button b &&
        b.Name is "HomeNav" or "ClipsNav" or "CaptureNav" or "SettingsNav";

    private static void OnInteractiveChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Control c) return;
        bool enabled = (bool)e.NewValue;
        if (c is CheckBox check)
        {
            if (enabled) { check.Checked += SwitchChanged; check.Unchecked += SwitchChanged; }
            else { check.Checked -= SwitchChanged; check.Unchecked -= SwitchChanged; }
        }
        else if (c is Button)
        {
            if (enabled)
            {
                c.MouseEnter += Enter; c.MouseLeave += Leave;
                c.PreviewMouseLeftButtonDown += Down; c.PreviewMouseLeftButtonUp += Up;
                c.LostMouseCapture += LostCapture;
            }
            else
            {
                c.MouseEnter -= Enter; c.MouseLeave -= Leave;
                c.PreviewMouseLeftButtonDown -= Down; c.PreviewMouseLeftButtonUp -= Up;
                c.LostMouseCapture -= LostCapture;
            }
        }
        if (enabled) { c.Unloaded += Unloaded; c.IsEnabledChanged += ControlEnabledChanged; }
        else { c.Unloaded -= Unloaded; c.IsEnabledChanged -= ControlEnabledChanged; Reset(c); }
    }

    private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is Control c && !(bool)e.NewValue) Reset(c);
    }
    private static void ControlEnabledChanged(object sender, DependencyPropertyChangedEventArgs e)
    { if (!(bool)e.NewValue && sender is Control c) Reset(c); }
    private static void Unloaded(object sender, RoutedEventArgs e) { if (sender is Control c) Reset(c); }
    private static void Enter(object sender, MouseEventArgs e) { if (sender is Control c && IsNav(c)) Apply(c, true, false); }
    private static void Leave(object sender, MouseEventArgs e) { if (sender is Control c) Apply(c, false, false); }
    private static void Down(object sender, MouseButtonEventArgs e) { if (sender is Control c) Apply(c, true, true); }
    private static void Up(object sender, MouseButtonEventArgs e) { if (sender is Control c) Apply(c, c.IsMouseOver, false); }
    private static void LostCapture(object sender, MouseEventArgs e) { if (sender is Control c) Apply(c, c.IsMouseOver, false); }

    private static bool Allowed(Control c) => GetEnabled(c) && c.IsEnabled && c.IsLoaded && c.IsVisible;

    private static void SwitchChanged(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox check || !Allowed(check) ||
            check.Template?.FindName("Knob", check) is not FrameworkElement knob) return;
        Reset(check);
        var slide = new TranslateTransform();
        knob.RenderTransform = slide;
        var state = new State { Content = knob, Slide = slide };
        States.Add(check, state);
        Animate(check, state, TranslateTransform.XProperty, check.IsChecked == true ? -16 : 16, 0, 115);
    }

    private static void Reset(Control c)
    {
        if (!States.TryGetValue(c, out var state)) return;
        state.Generation++;
        state.Slide.BeginAnimation(TranslateTransform.XProperty, null);
        state.Slide.BeginAnimation(TranslateTransform.YProperty, null);
        if (ReferenceEquals(state.Content.RenderTransform, state.Slide))
            state.Content.ClearValue(UIElement.RenderTransformProperty);
        States.Remove(c);
    }

    private static void Apply(Control c, bool hover, bool pressed)
    {
        if (!Allowed(c)) { Reset(c); return; }
        bool nav = IsNav(c);
        double to = nav ? (hover && !pressed ? 3 : 0) : (pressed ? 1.5 : 0);
        if (c.Template?.FindName("MotionContent", c) is not FrameworkElement content) return;
        if (States.TryGetValue(c, out var old) && !ReferenceEquals(old.Content, content)) Reset(c);
        if (!States.TryGetValue(c, out var state))
        {
            if (to == 0) return;
            var slide = new TranslateTransform();
            content.RenderTransform = slide;
            state = new State { Content = content, Slide = slide };
            States.Add(c, state);
        }
        if (Math.Abs(state.Target - to) < 0.001) return;
        var property = nav ? TranslateTransform.XProperty : TranslateTransform.YProperty;
        Animate(c, state, property, (double)state.Slide.GetValue(property), to, pressed ? 70 : 110);
    }

    private static void Animate(Control control, State state, DependencyProperty property,
        double from, double to, int milliseconds)
    {
        int generation = ++state.Generation;
        state.Target = to;
        state.Slide.BeginAnimation(property, null);
        state.Slide.SetValue(property, to);
        var animation = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(milliseconds))
        { FillBehavior = FillBehavior.Stop, EasingFunction = Ease };
        animation.Completed += (_, _) =>
        {
            if (state.Generation != generation) return;
            state.Slide.BeginAnimation(property, null);
            if (to == 0) Reset(control);
        };
        state.Slide.BeginAnimation(property, animation, HandoffBehavior.SnapshotAndReplace);
    }
}
