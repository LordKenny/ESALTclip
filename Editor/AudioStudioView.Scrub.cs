using System.Windows.Threading;

namespace ClipForge;

public sealed partial class AudioStudioView
{
    private readonly DispatcherTimer _scrubTimer = new(DispatcherPriority.Background)
    {
        Interval = TimeSpan.FromMilliseconds(120)
    };
    private double? _pendingScrub;

    // Mouse events update the cursor immediately. WPF receives at most one
    // expensive video seek per timer tick, then the exact final seek on release.
    private void PreviewScrub(double position)
    {
        if (!_active || !_ready || _loading || _exporting || _closed) return;
        _position = Math.Clamp(position, 0, _duration);
        _pendingScrub = _position;
        UpdateTime();
        if (!_scrubTimer.IsEnabled) _scrubTimer.Start();
    }

    private void ApplyScrubPreview()
    {
        if (!_active || !_ready || _playing || _loading || _exporting || _closed)
        { CancelScrub(); return; }
        if (_pendingScrub is not double target)
        { _scrubTimer.Stop(); return; }
        _pendingScrub = null;
        _video.Position = TimeSpan.FromSeconds(SourceTime(target));
    }

    private void FinishScrub(double position)
    {
        CancelScrub();
        if (!_active || !_ready || _loading || _exporting || _closed) return;
        Seek(position);
    }

    private void CancelScrub()
    {
        _scrubTimer.Stop();
        _pendingScrub = null;
    }
}
