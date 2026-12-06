using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace ClipForge.Helpers;

// Ordinary temporary desktop window. No game hooks, injected DLL or polling.
internal sealed class ClipSavedOverlay : Window
{
    private readonly Forms.Screen? _screen;
    private readonly string _corner;
    private readonly bool _animate;
    private readonly bool _capturablePreview;
    private readonly int _seconds;
    private readonly Border _surface;
    private readonly Grid _card;
    private readonly ScaleTransform _progressScale = new(1,1);
    private readonly TranslateTransform _slide = new();
    private readonly GradientStop _ledTop = new(Color.FromRgb(161,124,247),0);
    private readonly GradientStop _ledMid = new(Color.FromRgb(100,77,160),.53);
    private readonly GradientStop _ledEnd = new(Color.FromRgb(69,63,91),1);
    private readonly ScaleTransform _checkScale = new(1,1);
    private readonly System.Windows.Shapes.Path _checkMark;
    private readonly Border _checkBadge;
    private readonly SolidColorBrush _checkRing = new(Color.FromArgb(65,121,231,190));
    private const double CardWidth = 328, EdgeGap = 16;
    private const int EnterMs = 250, ExitMs = 210;
    private double SlideDistance => (_corner.EndsWith("left",StringComparison.Ordinal)?-1:1)*(CardWidth+EdgeGap);
    private readonly DispatcherTimer _lifetime;
    private bool _closed;

    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x20, WsExToolWindow = 0x80, WsExNoActivate = 0x08000000;
    private const int WmMouseActivate = 0x21, WmNcHitTest = 0x84;
    private const uint SwpNoActivate = 0x10, SwpNoSize = 0x1, SwpNoOwnerZOrder = 0x200;
    private const uint WdaExcludeFromCapture = 0x11;
    private static readonly IntPtr HwndTopmost = new(-1);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", EntryPoint="GetWindowLongPtrW", SetLastError=true)]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd,int index);
    [DllImport("user32.dll", EntryPoint="SetWindowLongPtrW", SetLastError=true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr hwnd,int index,IntPtr value);
    [DllImport("user32.dll", SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int cx,int cy,uint flags);
    [DllImport("user32.dll")]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hwnd,out Rect rect);
    [DllImport("user32.dll",SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hwnd,uint affinity);
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    private static Brush B(string hex)
    {
        var b=(Brush)new BrushConverter().ConvertFromString(hex)!;
        b.Freeze(); return b;
    }

    internal ClipSavedOverlay(Forms.Screen? screen,string corner,int seconds,bool animate,bool preview,bool capturablePreview=false)
    {
        _capturablePreview=preview && capturablePreview;
        _screen=screen; _corner=corner; _seconds=Math.Clamp(seconds,1,_capturablePreview?15:8);
        _animate=animate && SystemParameters.ClientAreaAnimation;
        // The small host touches the monitor edge; its clip prevents the card
        // spilling onto another display during the horizontal transition.
        Width=CardWidth+EdgeGap; Height=100; ResizeMode=ResizeMode.NoResize; WindowStyle=WindowStyle.None;
        AllowsTransparency=true; Background=Brushes.Transparent; ShowActivated=false;
        ShowInTaskbar=false; Topmost=true; Focusable=false; IsHitTestVisible=false;
        WindowStartupLocation=WindowStartupLocation.Manual;
        Title="ESALT Clip notification"; FontFamily=new FontFamily("Segoe UI");
        TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(this,TextRenderingMode.Auto);
        var body=new Grid();
        body.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        body.RowDefinitions.Add(new(){Height=new GridLength(3)});
        var line=new Grid{Margin=new Thickness(14,11,14,9)};
        line.ColumnDefinitions.Add(new(){Width=new GridLength(44)});
        line.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        line.ColumnDefinitions.Add(new(){Width=new GridLength(28)});
        var iconFill=new LinearGradientBrush(Color.FromRgb(164,132,250),Color.FromRgb(112,75,222),45);
        iconFill.Freeze();
        var mark=new Border{Background=iconFill,BorderBrush=B("#32FFFFFF"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(12),Width=44,Height=44,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Left,
            Child=new Viewbox{Margin=new Thickness(10),Child=new System.Windows.Shapes.Path{Fill=Brushes.White,Data=Geometry.Parse("M3,3 L22,3 L18,7 L8,7 L8,10 L17,10 L13,14 L8,14 L8,17 L22,17 L18,21 L3,21 Z")}}};
        line.Children.Add(mark);
        bool test=preview&&!_capturablePreview;
        var labels=new StackPanel{Margin=new Thickness(12,0,6,0),VerticalAlignment=VerticalAlignment.Center};
        var brand=new TextBlock{FontSize=10,FontWeight=FontWeights.SemiBold,Foreground=B("#C6B3FC"),Margin=new Thickness(0,0,0,4)};
        brand.Inlines.Add(new System.Windows.Documents.Run("ESALT CLIP"));
        brand.Inlines.Add(new System.Windows.Documents.Run("  /  REPLAY"){Foreground=B("#8C8A9F"),FontWeight=FontWeights.Normal});
        labels.Children.Add(brand);
        labels.Children.Add(new TextBlock{Text=test?"Aperçu de l’overlay":"Clip enregistré",FontSize=18,FontWeight=FontWeights.SemiBold,Foreground=B("#FAF9FF"),TextTrimming=TextTrimming.CharacterEllipsis,LineHeight=22,LineStackingStrategy=LineStackingStrategy.BlockLineHeight});
        labels.Children.Add(new TextBlock{Text=test?"Aucun clip créé":"Prêt dans ta bibliothèque",FontSize=11.5,Foreground=B("#B7B6C8"),Margin=new Thickness(0,4,0,0),TextTrimming=TextTrimming.CharacterEllipsis});
        Grid.SetColumn(labels,1);line.Children.Add(labels);
        // A vector check is drawn once, rather than animated text or a shader.
        _checkMark=new System.Windows.Shapes.Path{Data=Geometry.Parse("M 2,7 L 6,11 L 14,3"),Stroke=B("#A2F5D6"),StrokeThickness=2,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeDashCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round};
        _checkBadge=new Border{Width=28,Height=28,CornerRadius=new CornerRadius(14),Background=B("#2179E7BE"),BorderBrush=_checkRing,BorderThickness=new Thickness(1),VerticalAlignment=VerticalAlignment.Center,
            RenderTransform=_checkScale,RenderTransformOrigin=new Point(.5,.5),Child=new Viewbox{Width=14,Height=14,Child=_checkMark}};
        Grid.SetColumn(_checkBadge,2);line.Children.Add(_checkBadge);
        body.Children.Add(line);
        var progressFill=new LinearGradientBrush(Color.FromRgb(121,82,232),Color.FromRgb(194,164,255),0);
        progressFill.Freeze();
        var progress=new Border{Background=progressFill,CornerRadius=new CornerRadius(2),RenderTransform=_progressScale,RenderTransformOrigin=new Point(0,.5)};
        var track=new Grid{Background=B("#302B40"),ClipToBounds=true,Margin=new Thickness(14,0,14,0)};
        track.Children.Add(progress);Grid.SetRow(track,1);body.Children.Add(track);
        bool left=_corner.EndsWith("left",StringComparison.Ordinal);
        var led=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(1,1)};
        led.GradientStops.Add(_ledTop);led.GradientStops.Add(_ledMid);led.GradientStops.Add(_ledEnd);
        _surface=new Border{Width=CardWidth,HorizontalAlignment=left?HorizontalAlignment.Left:HorizontalAlignment.Right,
            Margin=left?new Thickness(EdgeGap,0,0,0):new Thickness(0,0,EdgeGap,0),
            Background=B("#F51B1D29"),BorderBrush=led,BorderThickness=new Thickness(1.5),CornerRadius=new CornerRadius(15),Padding=new Thickness(0,0,0,8),Child=body};
        // A very thin translucent outer rim gives a restrained LED glow
        // without DropShadowEffect, BlurEffect or an enlarged render target.
        var rim=new Border{Width=CardWidth,HorizontalAlignment=left?HorizontalAlignment.Left:HorizontalAlignment.Right,
            Margin=left?new Thickness(EdgeGap,0,0,0):new Thickness(0,0,EdgeGap,0),
            BorderBrush=B("#247F5BDB"),BorderThickness=new Thickness(3),CornerRadius=new CornerRadius(16),IsHitTestVisible=false};
        _card=new Grid{Opacity=0,RenderTransform=_slide};
        _card.Children.Add(_surface);_card.Children.Add(rim);
        var host=new Grid{ClipToBounds=true,Background=Brushes.Transparent};
        host.Children.Add(_card);
        Content=host;
        SourceInitialized+=(_,_)=>ConfigureNative();
        _lifetime=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromSeconds(_seconds)};
        _lifetime.Tick+=(_,_)=>BeginDismiss();
        Closed+=(_,_)=>{
            _closed=true;_lifetime.Stop();
            _card.BeginAnimation(OpacityProperty,null);
            _slide.BeginAnimation(TranslateTransform.XProperty,null);
            _progressScale.BeginAnimation(ScaleTransform.ScaleXProperty,null);
            _ledTop.BeginAnimation(GradientStop.ColorProperty,null);
            _ledMid.BeginAnimation(GradientStop.ColorProperty,null);
            _ledEnd.BeginAnimation(GradientStop.ColorProperty,null);
            _checkScale.BeginAnimation(ScaleTransform.ScaleXProperty,null);
            _checkScale.BeginAnimation(ScaleTransform.ScaleYProperty,null);
            _checkMark.BeginAnimation(System.Windows.Shapes.Shape.StrokeDashOffsetProperty,null);
            _checkBadge.BeginAnimation(OpacityProperty,null);
            _checkRing.BeginAnimation(SolidColorBrush.ColorProperty,null);
        };
    }

    private void ConfigureNative()
    {
        var hwnd=new WindowInteropHelper(this).Handle;
        var source=HwndSource.FromHwnd(hwnd)??throw new InvalidOperationException("Fenêtre overlay indisponible.");
        long style=GetWindowLongPtr(hwnd,GwlExStyle).ToInt64();
        SetWindowLongPtr(hwnd,GwlExStyle,new IntPtr(style | WsExTransparent | WsExToolWindow | WsExNoActivate));
        const int required=WsExTransparent|WsExToolWindow|WsExNoActivate;
        if((GetWindowLongPtr(hwnd,GwlExStyle).ToInt64()&required)!=required)
            throw new InvalidOperationException("Mode sans focus indisponible.");
        source.AddHook(NativeHook);
        // Best effort: Windows/driver/capture backend decide whether this succeeds.
        try
        {
            if(!_capturablePreview && OperatingSystem.IsWindowsVersionAtLeast(10,0,19041)&&!SetWindowDisplayAffinity(hwnd,WdaExcludeFromCapture))
                Debug.WriteLine("ESALT overlay capture exclusion unavailable: "+Marshal.GetLastWin32Error());
        }
        catch(Exception ex){Debug.WriteLine(ex);}
    }

    private static IntPtr NativeHook(IntPtr hwnd,int msg,IntPtr wParam,IntPtr lParam,ref bool handled)
    {
        if(msg==WmMouseActivate){handled=true;return new IntPtr(3);}
        if(msg==WmNcHitTest){handled=true;return new IntPtr(-1);}
        return IntPtr.Zero;
    }

    internal void ShowNotification()
    {
        Show();
        var hwnd=new WindowInteropHelper(this).Handle;
        var area=(_screen??Forms.Screen.PrimaryScreen)?.WorkingArea;
        if(area is null){Close();return;}
        var a=area.Value;
        // Move to the intended monitor and measure the actual physical size.
        // The surface remains invisible until it is in place.
        if(!SetWindowPos(hwnd,HwndTopmost,a.Left,a.Top,0,0,SwpNoActivate|SwpNoSize|SwpNoOwnerZOrder))
            throw new InvalidOperationException("Positionnement de l’overlay impossible.");
        UpdateLayout();
        if(!GetWindowRect(hwnd,out var rect))throw new InvalidOperationException("Dimensions de l’overlay indisponibles.");
        int w=rect.Right-rect.Left,h=rect.Bottom-rect.Top;
        uint dpi=GetDpiForWindow(hwnd);int margin=(int)Math.Round(16*(dpi==0?96:dpi)/96.0);
        // The edge gap belongs to the visual, not to the native host.
        int x=_corner.EndsWith("left",StringComparison.Ordinal)?a.Left:a.Right-w;
        int y=_corner.StartsWith("bottom",StringComparison.Ordinal)?a.Bottom-h-margin:a.Top+margin;
        x=Math.Clamp(x,a.Left,Math.Max(a.Left,a.Right-w));y=Math.Clamp(y,a.Top,Math.Max(a.Top,a.Bottom-h));
        if(!SetWindowPos(hwnd,HwndTopmost,x,y,0,0,SwpNoActivate|SwpNoSize|SwpNoOwnerZOrder))
            throw new InvalidOperationException("Positionnement de l’overlay impossible.");
        _card.Opacity=1;
        if(_animate)
        {
            var ease=new CubicEase{EasingMode=EasingMode.EaseOut};
            _slide.BeginAnimation(TranslateTransform.XProperty,new DoubleAnimation(SlideDistance,0,TimeSpan.FromMilliseconds(EnterMs)){FillBehavior=FillBehavior.Stop,EasingFunction=ease});
            _card.BeginAnimation(OpacityProperty,new DoubleAnimation(.25,1,TimeSpan.FromMilliseconds(EnterMs)){FillBehavior=FillBehavior.Stop});
            AnimateConfirmation();
            // Only short transforms during entrance/exit, plus a small progress strip.
            _progressScale.BeginAnimation(ScaleTransform.ScaleXProperty,new DoubleAnimation(1,0,TimeSpan.FromSeconds(_seconds)));
        }
        _lifetime.Start();
    }

    private static ColorAnimationUsingKeyFrames Pulse(Color resting,Color peak,int peakMs,int endMs)
    {
        var animation=new ColorAnimationUsingKeyFrames{Duration=TimeSpan.FromMilliseconds(endMs),FillBehavior=FillBehavior.Stop};
        animation.KeyFrames.Add(new LinearColorKeyFrame(resting,KeyTime.FromTimeSpan(TimeSpan.Zero)));
        animation.KeyFrames.Add(new LinearColorKeyFrame(peak,KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(peakMs))));
        animation.KeyFrames.Add(new LinearColorKeyFrame(resting,KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(endMs))));
        return animation;
    }

    private void AnimateConfirmation()
    {
        // One finite LED highlight across the border, not an endless RGB loop.
        _ledTop.BeginAnimation(GradientStop.ColorProperty,Pulse(_ledTop.Color,Color.FromRgb(222,198,255),240,610));
        _ledMid.BeginAnimation(GradientStop.ColorProperty,Pulse(_ledMid.Color,Color.FromRgb(187,143,255),330,680));
        _ledEnd.BeginAnimation(GradientStop.ColorProperty,Pulse(_ledEnd.Color,Color.FromRgb(115,210,183),400,740));

        // Trace the two segments of the check. Dash length is in stroke-width
        // units: 17 DIP of path / 2 DIP stroke is approximately 8.5.
        _checkMark.StrokeDashArray=new DoubleCollection{9,9};
        _checkMark.StrokeDashOffset=9;
        var trace=new DoubleAnimation(9,0,TimeSpan.FromMilliseconds(220)){
            BeginTime=TimeSpan.FromMilliseconds(180),FillBehavior=FillBehavior.Stop};
        trace.Completed+=(_,_)=>{if(!_closed){_checkMark.StrokeDashArray=null;_checkMark.StrokeDashOffset=0;}};
        _checkMark.BeginAnimation(System.Windows.Shapes.Shape.StrokeDashOffsetProperty,trace);
        _checkBadge.BeginAnimation(OpacityProperty,new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(190)){FillBehavior=FillBehavior.Stop});

        DoubleAnimationUsingKeyFrames Pop()
        {
            var a=new DoubleAnimationUsingKeyFrames{Duration=TimeSpan.FromMilliseconds(520),FillBehavior=FillBehavior.Stop};
            a.KeyFrames.Add(new LinearDoubleKeyFrame(.80,KeyTime.FromTimeSpan(TimeSpan.Zero)));
            a.KeyFrames.Add(new EasingDoubleKeyFrame(1.14,KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(270)),new CubicEase{EasingMode=EasingMode.EaseOut}));
            a.KeyFrames.Add(new EasingDoubleKeyFrame(1,KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(520)),new CubicEase{EasingMode=EasingMode.EaseOut}));
            return a;
        }
        _checkScale.BeginAnimation(ScaleTransform.ScaleXProperty,Pop());
        _checkScale.BeginAnimation(ScaleTransform.ScaleYProperty,Pop());
        _checkRing.BeginAnimation(SolidColorBrush.ColorProperty,Pulse(_checkRing.Color,Color.FromArgb(220,146,237,203),300,700));
    }

    private void BeginDismiss()
    {
        _lifetime.Stop();
        if(_closed)return;
        if(!_animate){Close();return;}
        var ease=new CubicEase{EasingMode=EasingMode.EaseIn};
        var slide=new DoubleAnimation(0,SlideDistance,TimeSpan.FromMilliseconds(ExitMs)){EasingFunction=ease};
        slide.Completed+=(_,_)=>{if(!_closed)Close();};
        _slide.BeginAnimation(TranslateTransform.XProperty,slide);
        _card.BeginAnimation(OpacityProperty,new DoubleAnimation(1,.2,TimeSpan.FromMilliseconds(ExitMs)));
    }
}
