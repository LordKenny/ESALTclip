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
    private readonly ScaleTransform _progressScale = new(1,1);
    private readonly TranslateTransform _slide = new();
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
        Width=308; Height=94; ResizeMode=ResizeMode.NoResize; WindowStyle=WindowStyle.None;
        AllowsTransparency=true; Background=Brushes.Transparent; ShowActivated=false;
        ShowInTaskbar=false; Topmost=true; Focusable=false; IsHitTestVisible=false;
        WindowStartupLocation=WindowStartupLocation.Manual;
        Title="ESALT Clip notification"; FontFamily=new FontFamily("Segoe UI");
        var body=new Grid();
        body.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        body.RowDefinitions.Add(new(){Height=new GridLength(3)});
        var line=new Grid{Margin=new Thickness(12,10,12,10)};
        line.ColumnDefinitions.Add(new(){Width=new GridLength(42)});
        line.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        line.ColumnDefinitions.Add(new(){Width=new GridLength(25)});
        var mark=new Border{Background=B("#7952E8"),CornerRadius=new CornerRadius(10),Width=38,Height=38,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Left,
            Child=new Viewbox{Margin=new Thickness(8),Child=new System.Windows.Shapes.Path{Fill=Brushes.White,Data=Geometry.Parse("M3,3 L22,3 L18,7 L8,7 L8,10 L17,10 L13,14 L8,14 L8,17 L22,17 L18,21 L3,21 Z")}}};
        line.Children.Add(mark);
        var labels=new StackPanel{Margin=new Thickness(10,0,6,0),VerticalAlignment=VerticalAlignment.Center};
        labels.Children.Add(new TextBlock{Text="ESALT CLIP  /  REPLAY",FontSize=9,FontWeight=FontWeights.SemiBold,Foreground=B("#C4B5FD"),Margin=new Thickness(0,0,0,4)});
        labels.Children.Add(new TextBlock{Text=preview&&!_capturablePreview?"Aperçu de l’overlay":"Clip enregistré",FontSize=16,FontWeight=FontWeights.SemiBold,Foreground=B("#F5F2FF"),TextTrimming=TextTrimming.CharacterEllipsis});
        labels.Children.Add(new TextBlock{Text=preview&&!_capturablePreview?"Aucun clip créé":"Disponible dans Bibliothèque",FontSize=10.5,Foreground=B("#B7B7C7"),Margin=new Thickness(0,3,0,0)});
        Grid.SetColumn(labels,1);line.Children.Add(labels);
        var check=new TextBlock{Text="\uE73E",FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=20,Foreground=B("#79E7BE"),VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
        Grid.SetColumn(check,2);line.Children.Add(check);
        body.Children.Add(line);
        var progress=new Border{Background=B("#9C7AF2"),RenderTransform=_progressScale,RenderTransformOrigin=new Point(0,.5)};
        var track=new Grid{Background=B("#302B40"),ClipToBounds=true,Margin=new Thickness(12,0,12,0)};
        track.Children.Add(progress);Grid.SetRow(track,1);body.Children.Add(track);
        _surface=new Border{Background=B("#F21A1B27"),BorderBrush=B("#806AAB"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(13),Padding=new Thickness(0,0,0,5),Child=body,Opacity=0,RenderTransform=_slide};
        Content=_surface;
        SourceInitialized+=(_,_)=>ConfigureNative();
        _lifetime=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromSeconds(_seconds)};
        _lifetime.Tick+=(_,_)=>BeginDismiss();
        Closed+=(_,_)=>{_closed=true;_lifetime.Stop();_surface.BeginAnimation(OpacityProperty,null);_slide.BeginAnimation(TranslateTransform.XProperty,null);_progressScale.BeginAnimation(ScaleTransform.ScaleXProperty,null);};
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
        int x=_corner.EndsWith("left",StringComparison.Ordinal)?a.Left+margin:a.Right-w-margin;
        int y=_corner.StartsWith("bottom",StringComparison.Ordinal)?a.Bottom-h-margin:a.Top+margin;
        x=Math.Clamp(x,a.Left,Math.Max(a.Left,a.Right-w));y=Math.Clamp(y,a.Top,Math.Max(a.Top,a.Bottom-h));
        if(!SetWindowPos(hwnd,HwndTopmost,x,y,0,0,SwpNoActivate|SwpNoSize|SwpNoOwnerZOrder))
            throw new InvalidOperationException("Positionnement de l’overlay impossible.");
        _surface.Opacity=1;
        if(_animate)
        {
            _surface.BeginAnimation(OpacityProperty,new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(150)){FillBehavior=FillBehavior.Stop});
            _slide.BeginAnimation(TranslateTransform.XProperty,new DoubleAnimation(_corner.EndsWith("left",StringComparison.Ordinal)?-9:9,0,TimeSpan.FromMilliseconds(150)){FillBehavior=FillBehavior.Stop});
            _progressScale.BeginAnimation(ScaleTransform.ScaleXProperty,new DoubleAnimation(1,0,TimeSpan.FromSeconds(_seconds)));
        }
        _lifetime.Start();
    }

    private void BeginDismiss()
    {
        _lifetime.Stop();
        if(_closed)return;
        if(!_animate){Close();return;}
        var fade=new DoubleAnimation(1,0,TimeSpan.FromMilliseconds(130));
        fade.Completed+=(_,_)=>{if(!_closed)Close();};
        _surface.BeginAnimation(OpacityProperty,fade);
    }
}
