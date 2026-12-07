using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClipForge.Helpers;

namespace ClipForge.Editor;

// Lazy, bounded thumbnail loading for visible recycled list items only.
// One FFmpeg process at a time; no persistent files, no fake images.
public sealed class ClipTile : Grid
{
    public static readonly DependencyProperty FileProperty=DependencyProperty.Register(nameof(File),typeof(string),typeof(ClipTile),new PropertyMetadata("",Changed));
    public static readonly DependencyProperty TitleProperty=DependencyProperty.Register(nameof(Title),typeof(string),typeof(ClipTile),new PropertyMetadata("",Changed));
    public static readonly DependencyProperty DetailProperty=DependencyProperty.Register(nameof(Detail),typeof(string),typeof(ClipTile),new PropertyMetadata("",Changed));
    public string File {get=>(string)GetValue(FileProperty);set=>SetValue(FileProperty,value);}
    public string Title {get=>(string)GetValue(TitleProperty);set=>SetValue(TitleProperty,value);}
    public string Detail {get=>(string)GetValue(DetailProperty);set=>SetValue(DetailProperty,value);}
    private readonly Image _image=new(){Stretch=Stretch.UniformToFill};
    private readonly TextBlock _title=new(){FontSize=11,TextTrimming=TextTrimming.CharacterEllipsis};
    private readonly TextBlock _detail=new(){FontSize=10,Foreground=Brushes.LightSlateGray,TextTrimming=TextTrimming.CharacterEllipsis};
    private readonly TextBlock _duration=new(){FontSize=10,Foreground=Brushes.White};
    private CancellationTokenSource? _request;
    private static readonly SemaphoreSlim Gate=new(1,1);
    private sealed record Preview(BitmapSource Image,string Duration);
    private static readonly Dictionary<string,Preview> Cache=new(StringComparer.OrdinalIgnoreCase);
    private static readonly Queue<string> Order=new();
    private static readonly object CacheLock=new();
    private const int CacheLimit=24;
    private static int CacheGeneration;
    internal static void ClearPreviewCache()
    {
        lock(CacheLock){Cache.Clear();Order.Clear();CacheGeneration++;}
    }

    private void ReleasePreview()
    {
        _request?.Cancel();
        _image.Source=null;
        _duration.Text="";
    }

    public ClipTile()
    {
        var stack=new StackPanel();
        var preview=new Grid{Height=94,ClipToBounds=true,Background=new SolidColorBrush(Color.FromRgb(17,19,29))};
        preview.Children.Add(new TextBlock{Text="\uE714",FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=22,Foreground=Brushes.SlateGray,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center});
        preview.Children.Add(_image);
        var duration=new Border{Background=new SolidColorBrush(Color.FromArgb(210,12,13,20)),CornerRadius=new CornerRadius(3),Padding=new Thickness(4,2,4,2),Margin=new Thickness(4),HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Bottom,Child=_duration};
        preview.Children.Add(duration);
        stack.Children.Add(new Border{CornerRadius=new CornerRadius(5),ClipToBounds=true,Child=preview});
        _title.Margin=new Thickness(0,6,0,3);stack.Children.Add(_title);stack.Children.Add(_detail);
        Children.Add(stack);Loaded+=(_,_)=>Start();Unloaded+=(_,_)=>ReleasePreview();
        IsVisibleChanged+=(_,_)=>{if(IsVisible)Start();else ReleasePreview();};
    }
    private static void Changed(DependencyObject d,DependencyPropertyChangedEventArgs e)
    {
        var tile=(ClipTile)d;
        if(e.Property==FileProperty)tile.Start();
        else {tile._title.Text=tile.Title;tile._detail.Text=tile.Detail;}
    }
    private async void Start()
    {
        _request?.Cancel();_image.Source=null;_duration.Text="";
        if(!IsLoaded||!IsVisible||string.IsNullOrWhiteSpace(File))return;
        using var cts=new CancellationTokenSource();_request=cts;
        string file=File;
        try
        {
            var info=new FileInfo(file);
            string key=file+"|"+info.Length+"|"+info.LastWriteTimeUtc.Ticks;
            Preview? result;
            int generation;
            lock(CacheLock){generation=CacheGeneration;Cache.TryGetValue(key,out result);}
            if(result is null)
            {
                await Gate.WaitAsync(cts.Token);
                try
                {
                    lock(CacheLock)Cache.TryGetValue(key,out result);
                    if(result is null)
                    {
                        result=await Task.Run(()=>ReadPreview(file,cts.Token),cts.Token);
                        lock(CacheLock)
                        {
                            if(generation==CacheGeneration&&!cts.IsCancellationRequested)
                            {
                                if(!Cache.ContainsKey(key)){Cache[key]=result;Order.Enqueue(key);}
                                while(Order.Count>CacheLimit)Cache.Remove(Order.Dequeue());
                            }
                        }
                    }
                }
                finally{Gate.Release();}
            }
            if(!cts.IsCancellationRequested&&File==file&&IsLoaded&&IsVisible)
            {_image.Source=result.Image;_duration.Text=result.Duration;}
        }
        catch(OperationCanceledException){}
        catch(Exception ex){Debug.WriteLine(ex);}
        finally{if(ReferenceEquals(_request,cts))_request=null;}
    }
    private static async Task<Preview> ReadPreview(string file,CancellationToken token)
    {
        string temp=Path.Combine(Path.GetTempPath(),"ESALT-thumb-"+Guid.NewGuid().ToString("N")+".jpg");
        try
        {
            await Tool("ffmpeg.exe",["-hide_banner","-loglevel","error","-nostdin","-y","-threads","1","-ss","0.1","-i",file,"-map","0:v:0","-frames:v","1","-vf","scale=224:-2","-threads","1",temp],token);
            var image=new BitmapImage();image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;
            using(var stream=System.IO.File.OpenRead(temp)){image.StreamSource=stream;image.EndInit();}
            image.Freeze();
            string duration="";
            try
            {
                string raw=await Tool("ffprobe.exe",["-v","error","-show_entries","format=duration","-of","default=nw=1:nk=1",file],token);
                if(double.TryParse(raw.Trim(),NumberStyles.Float,CultureInfo.InvariantCulture,out double seconds)&&double.IsFinite(seconds)&&seconds>=0&&seconds<86400)
                {var t=TimeSpan.FromSeconds(seconds);duration=$"{(int)t.TotalMinutes:00}:{t.Seconds:00}";}
            }
            catch(OperationCanceledException){throw;}
            catch(Exception ex){Debug.WriteLine(ex);}
            return new(image,duration);
        }
        finally{try{System.IO.File.Delete(temp);}catch(IOException){}}
    }
    private static async Task<string> Tool(string exe,string[] args,CancellationToken token)
    {
        var psi=new ProcessStartInfo(FFmpegLocator.Find(exe)){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var arg in args)psi.ArgumentList.Add(arg);
        using var p=Process.Start(psi)??throw new IOException("FFmpeg indisponible");
        try{p.PriorityClass=ProcessPriorityClass.BelowNormal;}catch(Exception){}
        var stdout=BoundedToolOutput.ReadAsync(p.StandardOutput,8192,keepTail:false);var stderr=BoundedToolOutput.ReadAsync(p.StandardError,8192,keepTail:true);
        try{await p.WaitForExitAsync(token).WaitAsync(TimeSpan.FromSeconds(12));}
        catch(Exception ex) when(ex is TimeoutException or OperationCanceledException)
        {try{if(!p.HasExited)p.Kill(true);}catch(Exception){}await p.WaitForExitAsync();await Task.WhenAll(stdout,stderr);throw;}
        var output=await stdout;var error=await stderr;
        if(p.ExitCode!=0)throw new IOException(error.Text);
        if(output.Truncated)throw new IOException("Métadonnées trop volumineuses.");
        return output.Text;
    }
}
