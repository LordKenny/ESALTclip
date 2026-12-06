using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace ClipForge;

public partial class MainWindow
{
    private FrameworkElement? _animatedPage;
    private FrameworkElement? _animatedTab;
    private Button? _selectedNavigation;
    private int _lastTabIndex;

    private bool MenuMotionAllowed =>
        MenuAnimationsCheckBox.IsChecked == true && SystemParameters.ClientAreaAnimation && WindowState != WindowState.Minimized;

    private void InitializeMotion()
    {
        // Called once, after InitializeComponent. The saved preferences are already loaded.
        MenuAnimationsCheckBox.IsChecked = _settings.MenuAnimationsEnabled;
        StartupAnimationCheckBox.IsChecked = _settings.StartupAnimationEnabled;
        MenuAnimationsCheckBox.Checked += MenuMotionChanged;
        MenuAnimationsCheckBox.Unchecked += MenuMotionChanged;
        SettingsTabs.SelectionChanged += SettingsTabChanged;
        _selectedNavigation = HomeNav;
        NavigationMarker.RenderTransform = new TranslateTransform();
        _lastTabIndex = SettingsTabs.SelectedIndex;
        NavigationRail.Loaded += (_, _) => MoveNavigationMarker(false);
        NavigationRail.SizeChanged += (_, _) => MoveNavigationMarker(false);
        UpdateMotionPreference();

        if (_settings.StartupAnimationEnabled && SystemParameters.ClientAreaAnimation)
        {
            StartupBrand.Opacity = 0;
            StartupOverlay.Visibility = Visibility.Visible;
            ContentRendered += PlayStartupIntro;
        }
        SystemParameters.StaticPropertyChanged += WindowsMotionChanged;
        StateChanged += (_, _) =>
        {
            UpdateMotionPreference();
            if (WindowState == WindowState.Minimized) HideStartupIntro();
        };
        Closed += MotionWindowClosed;
    }

    private void MenuMotionChanged(object sender, RoutedEventArgs e) => UpdateMotionPreference();

    private void WindowsMotionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SystemParameters.ClientAreaAnimation)) return;
        if (!Dispatcher.HasShutdownStarted)
        {
            _ = Dispatcher.BeginInvoke(new Action(() =>
            {
                UpdateMotionPreference();
                if (!SystemParameters.ClientAreaAnimation) HideStartupIntro();
            }));
        }
    }

    private void MotionWindowClosed(object? sender, EventArgs e)
    {
        SystemParameters.StaticPropertyChanged -= WindowsMotionChanged;
        ContentRendered -= PlayStartupIntro;
    }

    private void UpdateMotionPreference()
    {
        bool allowed = MenuMotionAllowed;
        if (MenuMotion.GetEnabled(this) != allowed) MenuMotion.SetEnabled(this, allowed);
        if (!allowed)
        {
            ResetMotion(_animatedPage);
            ResetMotion(_animatedTab);
            _animatedPage = null;
            _animatedTab = null;
            ResetMotion(PageHeading);
            MoveNavigationMarker(false);
        }
    }

    private static readonly CubicEase MenuEase = CreateMenuEase();
    private static CubicEase CreateMenuEase()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        ease.Freeze();
        return ease;
    }

    private static DoubleAnimation Motion(double from, double to, int milliseconds) => new()
    {
        From = from, To = to, Duration = TimeSpan.FromMilliseconds(milliseconds),
        FillBehavior = FillBehavior.Stop, EasingFunction = MenuEase
    };

    private static void ResetMotion(FrameworkElement? element)
    {
        if (element is null) return;
        element.BeginAnimation(OpacityProperty, null);
        if (element.RenderTransform is TranslateTransform slide && !slide.IsFrozen)
        {
            slide.BeginAnimation(TranslateTransform.YProperty, null);
            slide.BeginAnimation(TranslateTransform.XProperty, null);
            slide.X = 0;
            slide.Y = 0;
        }
        element.Opacity = 1;
    }

    // One short slide per page/tab. No animated opacity on large visual trees,
    // no cascades and no individual animation for each card or list item.
    private static void AnimateEntry(FrameworkElement element, double offset, int milliseconds,
        double opacity = 1, double horizontal = 0)
    {
        ResetMotion(element);
        if (offset != 0 || horizontal != 0)
        {
            if (element.RenderTransform is not TranslateTransform slide || slide.IsFrozen)
            {
                slide = new TranslateTransform();
                element.RenderTransform = slide;
            }
            if (offset != 0) slide.BeginAnimation(TranslateTransform.YProperty, Motion(offset, 0, milliseconds));
            else slide.BeginAnimation(TranslateTransform.XProperty, Motion(horizontal, 0, milliseconds));
        }
        if (opacity < 1) element.BeginAnimation(OpacityProperty, Motion(opacity, 1, milliseconds));
    }

    private void AnimatePageEntry(FrameworkElement page)
    {
        ResetMotion(_animatedPage);
        ResetMotion(_animatedTab);
        ResetMotion(PageHeading);
        _animatedPage = null;
        _animatedTab = null;
        if (!MenuMotionAllowed || WindowState == WindowState.Minimized) return;
        if (page == ClipsPage)
        {
            // Avoid recompositing a media player; animate only the heading.
            AnimateEntry(PageHeading, 0, 125, 0.72, 5);
            return;
        }
        _animatedPage = page;
        AnimateEntry(page, 5, 135);
    }

    private void UpdateNavigationMarker(Button selected)
    {
        _selectedNavigation = selected;
        MoveNavigationMarker(MenuMotionAllowed);
    }

    private void MoveNavigationMarker(bool animate)
    {
        if (_selectedNavigation is null || !NavigationRail.IsLoaded || _selectedNavigation.ActualHeight <= 0) return;
        if (NavigationMarker.RenderTransform is not TranslateTransform marker) return;
        var point = _selectedNavigation.TranslatePoint(new Point(0,
            Math.Max(0, (_selectedNavigation.ActualHeight - NavigationMarker.Height) / 2)), NavigationRail);
        double from = marker.Y;
        bool visible = NavigationMarker.Visibility == Visibility.Visible;
        marker.BeginAnimation(TranslateTransform.YProperty, null);
        marker.Y = point.Y;
        NavigationMarker.Visibility = Visibility.Visible;
        if (animate && visible && Math.Abs(from - point.Y) > 0.1)
            marker.BeginAnimation(TranslateTransform.YProperty, Motion(from, point.Y, 145));
    }

    private void SettingsTabChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.Source, SettingsTabs)) return;
        int direction = SettingsTabs.SelectedIndex >= _lastTabIndex ? 1 : -1;
        _lastTabIndex = SettingsTabs.SelectedIndex;
        if (!SettingsPage.IsVisible || !MenuMotionAllowed || WindowState == WindowState.Minimized) return;
        SettingsTabs.ApplyTemplate();
        if (SettingsTabs.Template?.FindName("PART_SelectedContentHost", SettingsTabs) is FrameworkElement host)
        {
            ResetMotion(_animatedTab);
            _animatedTab = host;
            AnimateEntry(host, 0, 125, 1, direction * 7);
        }
    }

    private void PlayStartupIntro(object? sender, EventArgs e)
    {
        ContentRendered -= PlayStartupIntro;
        if (!SystemParameters.ClientAreaAnimation || StartupOverlay.Visibility != Visibility.Visible)
        {
            HideStartupIntro();
            return;
        }

        StartupBrand.Opacity = 1;
        AnimateEntry(StartupBrand, 8, 240, 0);
        var line = new ScaleTransform(1, 1);
        StartupLine.RenderTransform = line;
        line.BeginAnimation(ScaleTransform.ScaleXProperty, Motion(0, 1, 300));

        var fade = Motion(1, 0, 160);
        fade.BeginTime = TimeSpan.FromMilliseconds(350);
        fade.Completed += (_, _) => HideStartupIntro();
        StartupOverlay.BeginAnimation(OpacityProperty, fade);
    }

    private void HideStartupIntro()
    {
        StartupOverlay.Visibility = Visibility.Collapsed;
        StartupOverlay.BeginAnimation(OpacityProperty, null);
        ResetMotion(StartupBrand);
        if (StartupLine.RenderTransform is ScaleTransform line && !line.IsFrozen)
            line.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        ContentRendered -= PlayStartupIntro;
    }
}
