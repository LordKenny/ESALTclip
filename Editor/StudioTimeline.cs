using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace ClipForge.Editor;

internal sealed record TimelineLane(string Name, string? Pcm, double Length, bool Muted, int SoundIndex = -1);

// Bounded viewport: a single lightweight drawing surface, rather than thousands
// of WPF controls. Time and track headers remain pinned while scrolling.
internal sealed class StudioTimeline : FrameworkElement
{
    private const double Header = 158, Ruler = 27, Lane = 36;
    private static Brush B(string hex) { var b = (Brush)new BrushConverter().ConvertFromString(hex)!; b.Freeze(); return b; }
    private static readonly Brush Bg=B("#11121A"), HeaderBg=B("#1B1D27"), GridLine=B("#2B2D39"), Fg=B("#E9EDF7"), Muted=B("#A7A9B8"),
        Video=B("#463663"), Audio=B("#233F4D"), Sound=B("#204D42"), Select=B("#C4B5FD"), Play=B("#BDA3FF"), Wave=B("#81BFC7");
    private readonly Dictionary<string, float[]> _waves = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _pending = new(StringComparer.OrdinalIgnoreCase);
    private int _generation;
    private bool _wavesSuspended;
    private static readonly SemaphoreSlim WaveGate = new(1,1);
    private CancellationTokenSource? _waveCancellation;
    private VideoPart[] _parts=[];
    private TimelineLane[] _lanes=[];
    private SoundLayer[] _sounds=[];
    private double _duration, _position, _zoom=20, _x, _y;
    private int _selectedPart, _selectedSound=-1;
    private bool _canEdit, _fit=true;
    private enum DragMode { None, Seek, Sound, Left, Right }
    private DragMode _drag;
    private int _dragIndex;
    private Point _origin;
    private double _delta;
    private double _dragStart;
    internal Action<double>? SeekRequested, ScrubPreviewRequested, ScrubFinished;
    private readonly DrawingVisual _playheadLayer = new();
    internal Action? PauseRequested;
    internal Action<int>? PartSelected;
    internal Action<int>? SoundSelected;
    internal Action<int,double>? SoundMoved;
    internal Action<int,bool,double>? PartTrimmed;
    internal Action? DeleteRequested, SplitRequested, UndoRequested, TogglePlayback;
    internal Action<int>? MuteRequested;
    internal event Action? ExtentsChanged;
    internal double HorizontalMaximum => Math.Max(0,_duration*_zoom+8-Math.Max(1,ActualWidth-Header));
    internal double VerticalMaximum => Math.Max(0,(_lanes.Length+1)*Lane-Math.Max(1,ActualHeight-Ruler));
    internal double HorizontalPage => Math.Max(1,ActualWidth-Header);
    internal double VerticalPage => Math.Max(1,ActualHeight-Ruler);
    internal double PixelsPerSecond => _zoom;

    internal StudioTimeline()
    {
        Focusable=true; ClipToBounds=true;
        AddVisualChild(_playheadLayer);
        SizeChanged+=(_,_)=>{if(_fit&&_duration>0)Fit();else{ClampOffsets();ExtentsChanged?.Invoke();InvalidateVisual();}};
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => index == 0 ? _playheadLayer : throw new ArgumentOutOfRangeException(nameof(index));

    internal void SetProject(MontageEdit? edit,IEnumerable<TimelineLane> lanes,int selectedPart,int selectedSound)
    {
        _parts=edit?.Parts.ToArray()??[];
        _sounds=edit?.Sounds.ToArray()??[];
        _duration=edit?.Duration??0;
        _lanes=lanes.ToArray(); _selectedPart=selectedPart; _selectedSound=selectedSound;
        if(_fit&&_duration>0)_zoom=Math.Clamp((ActualWidth-Header-8)/_duration,.05,480);
        ClampOffsets(); ExtentsChanged?.Invoke(); InvalidateVisual();
        var referenced = _lanes.Where(l => l.Pcm is not null).Select(l => l.Pcm!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var file in _waves.Keys.Where(f => !referenced.Contains(f)).ToArray()) _waves.Remove(file);
        QueueWaves();
    }
    private void QueueWaves()
    {
        if (_wavesSuspended || !_lanes.Any(l => l.Pcm is not null)) return;
        _waveCancellation ??= new CancellationTokenSource();
        foreach (var lane in _lanes)
            if (lane.Pcm is string file && !_waves.ContainsKey(file) && _pending.Add(file))
                _ = LoadWaveAsync(file, _generation, _waveCancellation.Token);
    }

    private void ClearWaves()
    {
        _generation++;
        _waveCancellation?.Cancel();
        _waveCancellation?.Dispose();
        _waveCancellation = null;
        _waves.Clear();
        _pending.Clear();
    }

    internal void SuspendWaves()
    {
        _wavesSuspended = true;
        ClearWaves();
        InvalidateVisual();
    }

    internal void ResumeWaves()
    {
        _wavesSuspended = false;
        QueueWaves();
    }

    internal void ClearProject()
    {
        _fit=true; ClearWaves(); _x=_y=0; _position=0;
        SetProject(null,[],0,-1);
    }
    internal void SetEditable(bool enabled) { _canEdit=enabled; IsEnabled=enabled; if(!enabled)CancelDrag(); }
    internal void SetPlayhead(double value)
    { if(Math.Abs(_position-value)<.00001)return; _position=value; DrawPlayhead(); }
    internal void SetSelection(int part,int sound) { _selectedPart=part;_selectedSound=sound;InvalidateVisual(); }
    internal void Scroll(double x,double y) { _x=x;_y=y;ClampOffsets();InvalidateVisual(); }
    internal void Zoom(double pixels)
    {
        _fit=false; double center=_position*_zoom-_x;
        _zoom=Math.Clamp(pixels,.05,480); _x=_position*_zoom-Math.Max(0,center);
        ClampOffsets();ExtentsChanged?.Invoke();InvalidateVisual();
    }
    internal void Fit()
    {
        if(_duration<=0)return;
        _fit=true;_zoom=Math.Clamp((ActualWidth-Header-8)/_duration,.05,480);_x=0;
        ClampOffsets();ExtentsChanged?.Invoke();InvalidateVisual();
    }
    private void ClampOffsets(){_x=Math.Clamp(_x,0,HorizontalMaximum);_y=Math.Clamp(_y,0,VerticalMaximum);}
    internal double OffsetX=>_x;
    internal double OffsetY=>_y;
    private double X(double time)=>Header+time*_zoom-_x;
    private double Y(int row)=>Ruler+row*Lane-_y;
    private double Time(double x)=>Math.Clamp((x-Header+_x)/_zoom,0,_duration);
    private static string Clock(double t)
    {var ts=TimeSpan.FromSeconds(Math.Max(0,t));return $"{(int)ts.TotalMinutes:00}:{ts.Seconds:00}"+(t%1>.001?$".{ts.Milliseconds/100}":"");}
    private void Text(DrawingContext dc,string text,double x,double y,double width,Brush color,double size=11)
    {
        if(width<8)return;
        var ft=new FormattedText(text,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,
            new Typeface("Segoe UI"),size,color,VisualTreeHelper.GetDpi(this).PixelsPerDip)
            {MaxTextWidth=width,MaxLineCount=1,Trimming=TextTrimming.CharacterEllipsis};
        dc.DrawText(ft,new Point(x,y));
    }
    private static void Line(DrawingContext dc,Brush b,double x1,double y1,double x2,double y2,double thickness=1)
        =>dc.DrawLine(new Pen(b,thickness),new Point(x1,y1),new Point(x2,y2));

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double w=ActualWidth,h=ActualHeight;
        if(w<=Header||h<=Ruler)return;
        dc.DrawRectangle(Bg,null,new Rect(0,0,w,h));
        dc.PushClip(new RectangleGeometry(new Rect(Header,Ruler,w-Header,h-Ruler)));
        for(int row=0;row<=_lanes.Length;row++)
        {
            double y=Y(row);
            if(y+Lane<Ruler||y>h)continue;
            if(row%2==0)dc.DrawRectangle(HeaderBg,null,new Rect(Header,y,w-Header,Lane));
            Line(dc,GridLine,Header,y+Lane,w,y+Lane);
        }
        double step=TickStep();
        double first=Math.Floor(_x/_zoom/step)*step;
        for(double t=first;t<=Math.Min(_duration+step,(_x+w-Header)/_zoom);t+=step)
            Line(dc,GridLine,X(t),Ruler,X(t),h);
        double at=0;
        for(int i=0;i<_parts.Length;i++)
        {
            var p=_parts[i]; double x=X(at),width=p.Length*_zoom;
            Block(dc,x,Y(0),width,Video,_selectedSound<0&&i==_selectedPart,$"Clip {i+1}  ·  {p.Length:0.0}s",null,0,0,false);
            if(_selectedSound<0&&i==_selectedPart&&width>12)
            {
                Line(dc,Select,x+3,Y(0)+7,x+3,Y(0)+Lane-7,2);
                Line(dc,Select,x+width-3,Y(0)+7,x+width-3,Y(0)+Lane-7,2);
            }
            for(int j=0;j<_lanes.Length;j++)
            {
                var lane=_lanes[j];if(lane.SoundIndex>=0)continue;
                Block(dc,x,Y(j+1),width,Audio,false,lane.Name,lane,p.Start,p.Length,lane.Muted);
            }
            at+=p.Length;
        }
        for(int j=0;j<_lanes.Length;j++)
        {
            var lane=_lanes[j];if(lane.SoundIndex<0||lane.SoundIndex>=_sounds.Length)continue;
            var s=_sounds[lane.SoundIndex];double length=Math.Min(lane.Length,_duration-s.Start);
            if(length>0)Block(dc,X(s.Start),Y(j+1),length*_zoom,Sound,lane.SoundIndex==_selectedSound,lane.Name,lane,0,length,lane.Muted);
        }
        if(_drag is DragMode.Sound or DragMode.Left or DragMode.Right && Math.Abs(_delta)>.001)
        {
            double x=X(_dragStart),newX=X(_dragStart+_delta);
            int row=_drag==DragMode.Sound?Array.FindIndex(_lanes,l=>l.SoundIndex==_dragIndex)+1:0;
            Line(dc,Select,newX,Y(row),newX,Y(row)+Lane,2);
            Line(dc,Muted,x,Y(row)+Lane-3,newX,Y(row)+Lane-3,2);
        }
        dc.Pop();
        // Pinned time ruler.
        dc.DrawRectangle(HeaderBg,null,new Rect(0,0,w,Ruler));
        dc.PushClip(new RectangleGeometry(new Rect(Header,0,w-Header,Ruler)));
        for(double t=first;t<=Math.Min(_duration+step,(_x+w-Header)/_zoom);t+=step)
        {
            Line(dc,Muted,X(t),Ruler-6,X(t),Ruler);
            Text(dc,Clock(t),X(t)+3,3,step*_zoom-5,Muted,10);
        }
        dc.Pop();
        // Pinned lane labels.
        dc.DrawRectangle(HeaderBg,null,new Rect(0,0,Header,h));
        dc.PushClip(new RectangleGeometry(new Rect(0,Ruler,Header,h-Ruler)));
        for(int row=0;row<=_lanes.Length;row++)
        {
            double y=Y(row);
            if(y+Lane<Ruler||y>h)continue;
            string name=row==0?"V1  Vidéo":$"A{row}  {_lanes[row-1].Name}";
            bool canMute=row>0&&_lanes[row-1].SoundIndex<0;
            dc.DrawRoundedRectangle(Bg,null,new Rect(8,y+7,27,22),4,4);
            Text(dc,row==0?"V1":$"A{row}",13,y+11,21,Muted,10);
            Text(dc,row==0?"Vidéo":_lanes[row-1].Name,42,y+10,canMute?Header-74:Header-48,Fg,11);
            if(canMute)
            {
                bool muted=_lanes[row-1].Muted;
                dc.DrawRoundedRectangle(muted?Sound:Bg,null,new Rect(Header-24,y+6,19,19),3,3);
                Text(dc,"M",Header-20,y+9,15,muted?Play:Muted,10);
            }
            Line(dc,GridLine,0,y+Lane,Header,y+Lane);
        }
        dc.Pop();
        Line(dc,GridLine,Header,0,Header,h);Line(dc,GridLine,0,Ruler,w,Ruler);
        DrawPlayhead();
    }

    // Only the small cursor layer is updated during scrubbing and playback.
    // The grid, labels, blocks and PCM waveforms stay in the retained base visual.
    private void DrawPlayhead()
    {
        using var dc=_playheadLayer.RenderOpen();
        double w=ActualWidth,h=ActualHeight;
        if(w<=Header||h<=Ruler||_duration<=0)return;
        Text(dc,Clock(_position),8,5,Header-12,Play,12);
        double px=X(_position);
        if(px<Header||px>w)return;
        dc.PushClip(new RectangleGeometry(new Rect(Header,0,w-Header,h)));
        Line(dc,Play,px,0,px,h,1.2);
        dc.DrawRoundedRectangle(Play,null,new Rect(px-4,2,8,11),2,2);
        dc.Pop();
    }

    private double TickStep()
    {
        foreach(double step in new[]{.25,.5,1,2,5,10,15,30,60,120,300,600,1800,3600})
            if(step*_zoom>=70)return step;
        return 3600;
    }
    private void Block(DrawingContext dc,double x,double y,double width,Brush color,bool selected,string label,TimelineLane? lane,double start,double length,bool muted)
    {
        if(width<.1||x+width<Header||x>ActualWidth||y+Lane<Ruler||y>ActualHeight)return;
        var rect=new Rect(x+1,y+3,Math.Max(1,width-2),Lane-6);
        dc.DrawRoundedRectangle(muted?HeaderBg:color,new Pen(selected?Select:GridLine,selected?1.4:1),rect,3,3);
        double visible=Math.Max(rect.X,Header);
        Text(dc,label,visible+5,rect.Y+2,Math.Min(rect.Right,ActualWidth)-visible-9,Fg,9);
        if(lane?.Pcm is string file&&_waves.TryGetValue(file,out var peaks)&&lane.Length>0&&length>0)
        {
            double a=Math.Max(rect.X,Header),b=Math.Min(rect.Right,ActualWidth),mid=rect.Bottom-7;
            for(double xx=a+1;xx<b;xx+=3)
            {
                double source=start+Math.Clamp((xx-x)/Math.Max(.1,width),0,1)*length;
                if(source>=lane.Length)continue;
                int index=Math.Clamp((int)(source/lane.Length*peaks.Length),0,peaks.Length-1);
                double amp=Math.Sqrt(Math.Clamp(peaks[index],0,1))*8;
                Line(dc,Wave,xx,mid-amp,xx,mid+amp);
            }
        }
    }

    private async Task LoadWaveAsync(string file,int generation,CancellationToken token)
    {
        try
        {
            await WaveGate.WaitAsync(token);
            float[] peaks;
            try { peaks=await Task.Run(()=>ReadPeaks(file,token),token); }
            finally { WaveGate.Release(); }
            if(generation==_generation && !_wavesSuspended && _lanes.Any(l => string.Equals(l.Pcm,file,StringComparison.OrdinalIgnoreCase)))
            {_waves[file]=peaks;InvalidateVisual();}
        }
        catch(OperationCanceledException){}
        catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex);}
        finally{if(generation==_generation)_pending.Remove(file);}
    }
    // Real sampled PCM peaks, independently opened so live audio's file pointer is untouched.
    private static float[] ReadPeaks(string file,CancellationToken token)
    {
        using var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        long frames=stream.Length/8;int bins=(int)Math.Clamp(frames/128,1,1024);
        var peaks=new float[bins];byte[] bytes=new byte[2048];
        for(int i=0;i<bins;i++)
        {
            token.ThrowIfCancellationRequested();
            long frame=i*frames/bins;stream.Position=frame*8;
            int n=stream.ReadAtLeast(bytes,(int)Math.Min(bytes.Length,(frames-frame)*8),false);
            float peak=0;
            for(int j=0;j+3<n;j+=4){float v=BitConverter.ToSingle(bytes,j);if(float.IsFinite(v))peak=Math.Max(peak,Math.Abs(v));}
            peaks[i]=peak;
        }
        return peaks;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);if(!_canEdit||_duration<=0)return;
        var p=e.GetPosition(this);Focus();
        int row=(int)Math.Floor((p.Y-Ruler+_y)/Lane);
        if(p.X<Header)
        {
            if(p.Y>=Ruler&&p.X>=Header-25&&row>0&&row<=_lanes.Length&&_lanes[row-1].SoundIndex<0)
                MuteRequested?.Invoke(row-1);
            return;
        }
        PauseRequested?.Invoke();_origin=p;_delta=0;double t=Time(p.X);_drag=DragMode.Seek;
        if(p.Y>=Ruler&&row>=0&&row<=_lanes.Length)
        {
            int sound=row>0?_lanes[row-1].SoundIndex:-1;
            if(sound>=0&&sound<_sounds.Length)
            {
                double start=_sounds[sound].Start,end=Math.Min(_duration,start+_lanes[row-1].Length);
                if(t>=start&&t<=end){SoundSelected?.Invoke(sound);_drag=DragMode.Sound;_dragIndex=sound;_dragStart=start;}
            }
            else
            {
                double at=0;
                for(int i=0;i<_parts.Length;i++)
                {
                    double end=at+_parts[i].Length;
                    if(t>=at&&t<=end)
                    {
                        PartSelected?.Invoke(i);
                        if(row==0&&_parts[i].Length*_zoom>=18)
                        {
                            if(Math.Abs(p.X-X(at))<7){_drag=DragMode.Left;_dragIndex=i;_dragStart=at;}
                            else if(Math.Abs(p.X-X(end))<7){_drag=DragMode.Right;_dragIndex=i;_dragStart=end;}
                        }
                        break;
                    }
                    at=end;
                }
            }
        }
        if(_drag==DragMode.Seek){SetPlayhead(t);ScrubPreviewRequested?.Invoke(t);}
        CaptureMouse();e.Handled=true;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if(_drag==DragMode.None||!IsMouseCaptured)return;
        var p=e.GetPosition(this);
        if(_drag==DragMode.Seek){double t=Time(p.X);SetPlayhead(t);ScrubPreviewRequested?.Invoke(t);}
        else
        {
            double d=(p.X-_origin.X)/_zoom;
            if(_drag==DragMode.Sound)
            {
                double start=Math.Clamp(_dragStart+d,0,Math.Max(0,_duration-.1));
                // Snap audio start to playhead, whole seconds, and video cuts within 7 pixels.
                var points=new List<double>{0,_position,Math.Round(start)};
                double boundary=0;foreach(var part in _parts){boundary+=part.Length;points.Add(boundary);}
                double nearest=points.OrderBy(x=>Math.Abs(x-start)).First();
                if(Math.Abs(nearest-start)*_zoom<7)start=Math.Clamp(nearest,0,Math.Max(0,_duration-.1));
                _delta=start-_dragStart;
            }
            else
            {
                double max=Math.Max(0,_parts[_dragIndex].Length-.1);
                _delta=_drag==DragMode.Left?Math.Clamp(d,0,max):Math.Clamp(d,-max,0);
            }
            InvalidateVisual();
        }
    }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);if(_drag==DragMode.None)return;
        var mode=_drag;int index=_dragIndex;double delta=_delta,start=_dragStart;
        _drag=DragMode.None;ReleaseMouseCapture();_delta=0;
        if(mode==DragMode.Seek){double t=Time(e.GetPosition(this).X);SetPlayhead(t);ScrubFinished?.Invoke(t);}
        else if(mode==DragMode.Sound&&Math.Abs(delta)>.001)SoundMoved?.Invoke(index,start+delta);
        else if((mode==DragMode.Left||mode==DragMode.Right)&&Math.Abs(delta)>=.025)PartTrimmed?.Invoke(index,mode==DragMode.Left,Math.Abs(delta));
        InvalidateVisual();e.Handled=true;
    }
    protected override void OnLostMouseCapture(MouseEventArgs e){base.OnLostMouseCapture(e);CancelDrag();}
    private void CancelDrag(){bool seek=_drag==DragMode.Seek;_drag=DragMode.None;_delta=0;if(IsMouseCaptured)ReleaseMouseCapture();if(seek)ScrubFinished?.Invoke(_position);InvalidateVisual();}
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);if(!_canEdit)return;
        if(e.Key==Key.Delete)DeleteRequested?.Invoke();
        else if(e.Key==Key.C)SplitRequested?.Invoke();
        else if(e.Key==Key.Z&&Keyboard.Modifiers.HasFlag(ModifierKeys.Control))UndoRequested?.Invoke();
        else if(e.Key==Key.Space)TogglePlayback?.Invoke();
        else if(e.Key==Key.Escape)CancelDrag();
        else return;
        e.Handled=true;
    }
}
