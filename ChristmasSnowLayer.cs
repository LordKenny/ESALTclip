using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace ClipForge;

// One lightweight drawing surface instead of dozens of animated WPF elements.
// No CompositionTarget.Rendering handler, no background timer while inactive.
public sealed class ChristmasSnowLayer : FrameworkElement
{
    private const int Count = 44;
    private readonly Flake[] _flakes = new Flake[Count];
    private readonly Random _random = new();
    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = new();
    private bool _seeded;
    private bool _shouldRun;

    private struct Flake
    {
        public double X, Y, Radius, Speed, Drift, Phase;
        public int Tone;
        public bool Crystal;
    }

    private static readonly Brush[] Tones =
    [
        FrozenBrush(72), FrozenBrush(110), FrozenBrush(155), FrozenBrush(205)
    ];
    private static readonly Pen[] CrystalPens = Tones.Select(b =>
    {
        var p = new Pen(b, 0.8);
        p.Freeze();
        return p;
    }).ToArray();

    private static Brush FrozenBrush(byte alpha)
    {
        var b = new SolidColorBrush(Color.FromArgb(alpha, 231, 245, 255));
        b.Freeze();
        return b;
    }

    public ChristmasSnowLayer()
    {
        _timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(33)
        };
        _timer.Tick += (_, _) => Advance();
        Unloaded += (_, _) => { _shouldRun = false; Pause(); };
        SizeChanged += (_, _) => RefreshTimer();
    }

    public void SetState(bool visible, bool running)
    {
        var next = visible ? Visibility.Visible : Visibility.Collapsed;
        if (Visibility != next) Visibility = next;
        if (visible && !_seeded) Seed();
        _shouldRun = visible && running;
        RefreshTimer();
        if (visible) InvalidateVisual();
    }

    private void RefreshTimer()
    {
        if (_shouldRun && IsVisible && ActualWidth > 0 && ActualHeight > 0)
        {
            if (!_timer.IsEnabled)
            {
                _clock.Restart();
                _timer.Start();
            }
        }
        else Pause();
    }

    private void Pause()
    {
        _timer.Stop();
        _clock.Reset(); // Never catch up elapsed background time.
    }

    private void Seed()
    {
        for (int i = 0; i < _flakes.Length; i++)
        {
            _flakes[i] = new Flake
            {
                X = _random.NextDouble(), Y = _random.NextDouble(),
                Radius = 0.9 + _random.NextDouble() * 2.4,
                Speed = 16 + _random.NextDouble() * 34,
                Drift = 3 + _random.NextDouble() * 12,
                Phase = _random.NextDouble() * Math.Tau,
                Tone = _random.Next(Tones.Length), Crystal = i % 7 == 0
            };
        }
        _seeded = true;
    }

    private void Advance()
    {
        double seconds = Math.Min(0.066, _clock.Elapsed.TotalSeconds);
        _clock.Restart();
        double width = ActualWidth, height = ActualHeight;
        if (width <= 0 || height <= 0) return;
        for (int i = 0; i < _flakes.Length; i++)
        {
            ref Flake f = ref _flakes[i];
            f.Phase = (f.Phase + seconds * 0.9) % Math.Tau;
            f.X += Math.Sin(f.Phase) * f.Drift * seconds / width;
            f.Y += f.Speed * seconds / height;
            if (f.Y > 1 + 8 / height)
            {
                f.Y = -8 / height;
                f.X = _random.NextDouble();
            }
            if (f.X > 1 + 8 / width) f.X = -8 / width;
            if (f.X < -8 / width) f.X = 1 + 8 / width;
        }
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (!_seeded || ActualWidth <= 0 || ActualHeight <= 0) return;
        foreach (var f in _flakes)
        {
            double x = f.X * ActualWidth, y = f.Y * ActualHeight;
            var center = new Point(x, y);
            if (!f.Crystal)
            {
                dc.DrawEllipse(Tones[f.Tone], null, center, f.Radius, f.Radius);
                continue;
            }
            double r = f.Radius + 1.8;
            var pen = CrystalPens[f.Tone];
            dc.DrawLine(pen, new Point(x-r,y), new Point(x+r,y));
            dc.DrawLine(pen, new Point(x-r*0.5,y-r*0.866), new Point(x+r*0.5,y+r*0.866));
            dc.DrawLine(pen, new Point(x-r*0.5,y+r*0.866), new Point(x+r*0.5,y-r*0.866));
        }
    }
}
