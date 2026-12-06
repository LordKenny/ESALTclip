using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using ClipForge.Helpers;
using Microsoft.Win32;

namespace ClipForge.Editor;

internal sealed class MontageWindow : Window
{
    private readonly string _source;
    private readonly SourceTrack[] _tracks;
    private readonly MontageEdit _edit;
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "ESALTMontage-" + Guid.NewGuid().ToString("N"));
    private readonly MediaElement _video = new() { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Manual, Stretch = Stretch.Uniform, ScrubbingEnabled = true };
    private readonly Slider _seek = new() { Minimum = 0, IsMoveToPointEnabled = true };
    private readonly Grid _segments = new();
    private readonly Grid _soundTimeline = new();
    private readonly ListBox _sounds = new();
    private readonly TextBox _soundStart = new();
    private readonly Slider _soundGain = new() { Minimum = 0, Maximum = 200, Value = 65 };
    private readonly TextBlock _time = new(), _status = new(), _mode = new(), _soundGainLabel = new();
    private readonly Button _play, _split, _delete, _undo, _reset, _add, _removeSound, _applySound, _preview, _export, _cancel;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private readonly List<Button> _segmentButtons = new();
    private CancellationTokenSource? _renderCancellation;
    private bool _ready, _playing, _rendered, _updating, _busy, _closing, _dirty;
    private bool _closeAfterRender;
    private double _position;
    private int _selected;
    private int _sourcePart;
    private string? _previewFile;
    private static Brush B(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;
    private static readonly Brush Panel = B("#151B28"), Purple = B("#7952E8"), Muted = B("#9CA5B8"), Text = B("#E9EDF7"), Dark = B("#0B0E15");

    internal MontageWindow(string source, double duration, SourceTrack[] tracks)
    {
        _source = source;
        _tracks = tracks;
        _edit = new MontageEdit(duration);
        Title = "ESALT Clip — Studio de montage";
        Width = 1200; Height = 820; MinWidth = 850; MinHeight = 650;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Dark; Foreground = Text; FontFamily = new FontFamily("Segoe UI");
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.CanResize;
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 35, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0), UseAeroCaptionButtons = false });
        _play = Button("Lire", (_, _) => TogglePlayback());
        _split = Button("Scinder", (_, _) => { Pause(); if (_edit.Split(_position)) Changed(); else Status("Place le curseur à l'intérieur d'un segment (au moins 0,1 s de chaque côté)."); });
        _delete = Button("Supprimer le segment", (_, _) => { Pause(); if (_edit.Remove(_selected)) Changed(); else Status("Garde au moins un segment vidéo."); });
        _undo = Button("Annuler", (_, _) => { Pause(); _edit.Undo(); Changed(); });
        _reset = Button("Réinitialiser", (_, _) => { Pause(); _edit.Reset(); _position = 0; Changed(); });
        _add = Button("+ Ajouter un son", (_, _) => AddSound());
        _removeSound = Button("Retirer", (_, _) => { if (_sounds.SelectedIndex >= 0) { _edit.RemoveSound(_sounds.SelectedIndex); Changed(); } });
        _applySound = Button("Appliquer", (_, _) => ApplySound());
        _preview = Button("Prévisualiser le montage", async (_, _) => await RenderAsync(true), true);
        _export = Button("Exporter MP4", async (_, _) => await RenderAsync(false), true);
        _cancel = Button("Annuler le rendu", (_, _) => _renderCancellation?.Cancel());
        _cancel.Visibility = Visibility.Collapsed;

        Content = Build();
        _video.MediaOpened += (_, _) =>
        {
            if (_closing) return;
            _ready = true;
            _video.Position = TimeSpan.FromSeconds(_rendered ? _position : _edit.SourceTime(_position));
            _video.Pause();
            UpdateControls();
        };
        _video.MediaEnded += (_, _) => { if (!_rendered && _position < _edit.Duration - .1) Tick(); else { Pause(); _position = _edit.Duration; UpdatePosition(); } };
        _video.MediaFailed += (_, e) => { _ready = false; Pause(); Status("Lecture impossible : " + e.ErrorException.Message); };
        _timer.Tick += (_, _) => Tick();
        _seek.ValueChanged += (_, _) => { if (!_updating && !_busy) Seek(_seek.Value); };
        _sounds.SelectionChanged += (_, _) => LoadSoundFields();
        _soundGain.ValueChanged += (_, _) => _soundGainLabel.Text = Math.Round(_soundGain.Value) + " %";
        Loaded += (_, _) => { OpenSource(); Refresh(); };
        Closed += (_, _) => { _timer.Stop(); _video.Close(); try { if (Directory.Exists(_temp)) Directory.Delete(_temp, true); } catch (Exception ex) { Debug.WriteLine(ex); } };
    }

    private static Button Button(string label, RoutedEventHandler action, bool primary = false)
    {
        var b = new Button { Content = label, Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 0, 7, 6), MinHeight = 32,
            Foreground = Text, Background = primary ? Purple : B("#252D3E"), BorderBrush = B("#343D50"), Cursor = Cursors.Hand };
        b.Click += action; return b;
    }

    private static TextBlock Label(string value, double size = 12) => new() { Text = value, FontSize = size, Foreground = Muted, Margin = new Thickness(0, 0, 0, 6), TextWrapping = TextWrapping.Wrap };
    private static Border Card(UIElement child) => new() { Background = Panel, BorderBrush = B("#252D3E"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(12), Child = child };
    private static void Put(Grid grid, UIElement child, int row, int column = 0) { Grid.SetRow(child, row); Grid.SetColumn(child, column); grid.Children.Add(child); }

    private UIElement Build()
    {
        var root = new Grid { Background = Dark };
        root.RowDefinitions.Add(new() { Height = new GridLength(40) });
        root.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        var caption = new DockPanel { Background = B("#121722"), Margin = new Thickness(7, 5, 7, 0) };
        var close = Button("×", (_, _) => Close()); close.Width = 42; close.Margin = new Thickness(0);
        WindowChrome.SetIsHitTestVisibleInChrome(close, true);
        DockPanel.SetDock(close, Dock.Right); caption.Children.Add(close);
        var maximize = Button("□", (_, _) => { if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this); else SystemCommands.MaximizeWindow(this); });
        maximize.Width = 42; maximize.Margin = new Thickness(0);
        WindowChrome.SetIsHitTestVisibleInChrome(maximize, true);
        DockPanel.SetDock(maximize, Dock.Right); caption.Children.Add(maximize);
        caption.Children.Add(new TextBlock { Text = "ESALT   /   STUDIO DE MONTAGE", FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        Put(root, caption, 0);

        var body = new Grid { Margin = new Thickness(18, 12, 18, 12) };
        body.RowDefinitions.Add(new() { Height = GridLength.Auto });
        body.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star), MinHeight = 120 });
        body.RowDefinitions.Add(new() { Height = GridLength.Auto });
        body.RowDefinitions.Add(new() { Height = new GridLength(185) });
        body.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var top = new DockPanel { LastChildFill = true };
        var exportBar = new WrapPanel(); exportBar.Children.Add(_preview); exportBar.Children.Add(_export); exportBar.Children.Add(_cancel);
        DockPanel.SetDock(exportBar, Dock.Right); top.Children.Add(exportBar);
        var heading = new StackPanel();
        heading.Children.Add(new TextBlock { Text = "Montage", FontSize = 24, FontWeight = FontWeights.SemiBold });
        heading.Children.Add(Label(Path.GetFileName(_source)));
        top.Children.Add(heading); Put(body, top, 0);

        var work = new Grid { Margin = new Thickness(0, 8, 0, 10) };
        work.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        work.ColumnDefinitions.Add(new() { Width = new GridLength(280) });
        var preview = new DockPanel();
        _mode.Text = "APERÇU SOURCE · audio original"; _mode.Foreground = Muted; _mode.Margin = new Thickness(4);
        DockPanel.SetDock(_mode, Dock.Top); preview.Children.Add(_mode); preview.Children.Add(_video);
        Put(work, new Border { Background = B("#080A10"), BorderBrush = B("#30384A"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), ClipToBounds = true, Child = preview }, 0);
        var soundPanel = new DockPanel();
        var soundHeader = new StackPanel();
        soundHeader.Children.Add(Label("SONS AJOUTÉS"));
        soundHeader.Children.Add(_add);
        DockPanel.SetDock(soundHeader, Dock.Top); soundPanel.Children.Add(soundHeader);
        var inspector = new StackPanel();
        inspector.Children.Add(Label("Position sur le montage (secondes)"));
        _soundStart.Background = Dark; _soundStart.Foreground = Text; _soundStart.BorderBrush = Muted; _soundStart.Padding = new Thickness(5);
        inspector.Children.Add(_soundStart);
        var gainRow = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        _soundGainLabel.Text = "65 %"; _soundGainLabel.Foreground = Muted;
        DockPanel.SetDock(_soundGainLabel, Dock.Right); gainRow.Children.Add(_soundGainLabel); gainRow.Children.Add(Label("Volume")); inspector.Children.Add(gainRow);
        inspector.Children.Add(_soundGain);
        var soundActions = new WrapPanel(); soundActions.Children.Add(_applySound); soundActions.Children.Add(_removeSound); inspector.Children.Add(soundActions);
        DockPanel.SetDock(inspector, Dock.Bottom); soundPanel.Children.Add(inspector);
        _sounds.Background = Dark; _sounds.Foreground = Text; _sounds.BorderBrush = B("#343D50"); _sounds.Margin = new Thickness(0, 4, 0, 8);
        soundPanel.Children.Add(_sounds);
        var soundCard = Card(soundPanel); soundCard.Margin = new Thickness(12, 0, 0, 0); Put(work, soundCard, 0, 1);
        Put(body, work, 1);
        var controls = new DockPanel();
        DockPanel.SetDock(_play, Dock.Left); controls.Children.Add(_play);
        _time.MinWidth = 125; _time.VerticalAlignment = VerticalAlignment.Center; _time.Foreground = Text; _time.Margin = new Thickness(10, 0, 0, 0);
        DockPanel.SetDock(_time, Dock.Right); controls.Children.Add(_time); controls.Children.Add(_seek);
        Put(body, controls, 2);

        var timeline = new StackPanel();
        var toolbar = new WrapPanel();
        toolbar.Children.Add(_split); toolbar.Children.Add(_delete); toolbar.Children.Add(_undo); toolbar.Children.Add(_reset);
        timeline.Children.Add(toolbar);
        timeline.Children.Add(Label("VIDÉO · clique sur un segment pour le sélectionner"));
        _segments.Height = 40; timeline.Children.Add(_segments);
        timeline.Children.Add(new TextBlock { Text = "AUDIO AJOUTÉ · positions de départ", Foreground = Muted, FontSize = 11, Margin = new Thickness(0, 8, 0, 4) });
        _soundTimeline.Height = 22; _soundTimeline.Background = B("#0B0E15"); timeline.Children.Add(_soundTimeline);
        Put(body, Card(timeline), 3);
        _status.Foreground = Muted; _status.TextWrapping = TextWrapping.Wrap; _status.Margin = new Thickness(0, 8, 0, 0);
        _status.Text = "Scinde à la position du curseur, puis supprime le segment inutile. Le clip original est conservé.";
        Put(body, _status, 4); Put(root, body, 1);
        return root;
    }

    private void Status(string message) => _status.Text = message;
    private static string T(double seconds) => TimeSpan.FromSeconds(Math.Max(0, seconds)).ToString(@"mm\:ss\.f");
    private void OpenSource()
    {
        _ready = false; _rendered = false; _video.Stop(); _video.Close();
        _mode.Text = "APERÇU SOURCE · les sons ajoutés et le mix final sont audibles dans Prévisualiser le montage";
        _video.Source = new Uri(_source, UriKind.Absolute);
        _video.Volume = .8; _video.Play(); _video.Pause();
    }

    private void TogglePlayback()
    {
        if (!_ready || _busy) return;
        if (_playing) { Pause(); return; }
        if (_position >= _edit.Duration - .05) Seek(0);
        _video.Position = TimeSpan.FromSeconds(_rendered ? _position : _edit.SourceTime(_position));
        _sourcePart = _edit.Locate(_position).Index;
        _video.Play(); _playing = true; _timer.Start(); UpdateControls();
    }

    private void Pause()
    {
        _timer.Stop();
        if (_playing) _video.Pause();
        _playing = false;
        UpdateControls();
    }

    private void Seek(double position)
    {
        _position = Math.Clamp(position, 0, _edit.Duration);
        var (index, _) = _edit.Locate(_position); _sourcePart = index;
        if (_ready) _video.Position = TimeSpan.FromSeconds(_rendered ? _position : _edit.SourceTime(_position));
        UpdatePosition();
    }

    private void Tick()
    {
        if (!_playing || !_ready) return;
        double raw = _video.Position.TotalSeconds;
        if (_rendered) _position = Math.Clamp(raw, 0, _edit.Duration);
        else
        {
            var part = _edit.Parts[_sourcePart];
            if (raw >= part.End - .015)
            {
                if (_sourcePart == _edit.Parts.Count - 1) _position = _edit.Duration;
                else
                {
                    _sourcePart++;
                    _position = _edit.PartStart(_sourcePart);
                    _video.Position = TimeSpan.FromSeconds(_edit.Parts[_sourcePart].Start);
                }
            }
            else _position = _edit.PartStart(_sourcePart) + Math.Clamp(raw - part.Start, 0, part.Length);
        }
        if (_position >= _edit.Duration - .015) { Pause(); _position = _edit.Duration; }
        UpdatePosition();
    }

    private void UpdatePosition()
    {
        _updating = true;
        _seek.Maximum = Math.Max(.1, _edit.Duration); _seek.Value = Math.Clamp(_position, 0, _edit.Duration);
        _updating = false; _time.Text = $"{T(_position)} / {T(_edit.Duration)}";
    }

    private void Changed()
    {
        Pause(); _dirty = true;
        if (_rendered) OpenSource();
        _position = Math.Clamp(_position, 0, _edit.Duration);
        _selected = Math.Clamp(_selected, 0, _edit.Parts.Count - 1);
        Seek(_position); Refresh();
        Status("Montage modifié. Prévisualise le résultat complet pour entendre les sons et le mixage.");
    }

    private void Refresh()
    {
        _segments.Children.Clear(); _segments.ColumnDefinitions.Clear(); _segmentButtons.Clear();
        for (int i = 0; i < _edit.Parts.Count; i++)
        {
            int index = i; var p = _edit.Parts[i];
            _segments.ColumnDefinitions.Add(new() { Width = new GridLength(p.Length, GridUnitType.Star) });
            var b = Button($"{i + 1} · {T(p.Length)}", (_, _) =>
            {
                _selected = index; Seek(_edit.PartStart(index)); PaintSelection();
            });
            b.Margin = new Thickness(1); b.Padding = new Thickness(2); b.MinWidth = 0; b.ToolTip = $"{T(p.Start)} – {T(p.End)}";
            _segmentButtons.Add(b); Put(_segments, b, 0, i);
        }
        PaintSelection();
        _sounds.Items.Clear();
        for (int i = 0; i < _edit.Sounds.Count; i++)
        {
            var sound = _edit.Sounds[i];
            _sounds.Items.Add($"{i + 1} · {Path.GetFileName(sound.File)} · {T(sound.Start)}");
        }
        if (_sounds.Items.Count > 0) _sounds.SelectedIndex = 0;
        _soundTimeline.Children.Clear(); _soundTimeline.ColumnDefinitions.Clear();
        // One marker per sound, placed proportionally on the output timeline.
        var markerCanvas = new Canvas { ClipToBounds = true };
        _soundTimeline.Children.Add(markerCanvas);
        void DrawMarkers()
        {
            markerCanvas.Children.Clear();
            foreach (var s in _edit.Sounds)
            {
                var mark = new Border { Background = B("#79E7BE"), Width = 5, Height = 20, CornerRadius = new CornerRadius(2), ToolTip = Path.GetFileName(s.File) };
                Canvas.SetLeft(mark, Math.Clamp(s.Start / _edit.Duration, 0, 1) * Math.Max(0, markerCanvas.ActualWidth - 5)); markerCanvas.Children.Add(mark);
            }
        }
        markerCanvas.SizeChanged += (_, _) => DrawMarkers();
        DrawMarkers(); UpdatePosition(); UpdateControls();
    }

    private void PaintSelection()
    {
        for (int i = 0; i < _segmentButtons.Count; i++)
            _segmentButtons[i].Background = i == _selected ? Purple : B("#373052");
    }

    private void AddSound()
    {
        if (_busy || _edit.Sounds.Count >= MontageEdit.MaxSounds) return;
        var d = new OpenFileDialog { Filter = "Fichiers audio|*.mp3;*.wav;*.m4a;*.aac;*.flac;*.ogg;*.opus;*.wma|Tous les fichiers|*.*", CheckFileExists = true };
        if (d.ShowDialog(this) != true) return;
        if (_edit.AddSound(d.FileName, Math.Min(_position, Math.Max(0, _edit.Duration - .1)))) { Changed(); _sounds.SelectedIndex = _sounds.Items.Count - 1; }
    }

    private void LoadSoundFields()
    {
        int i = _sounds.SelectedIndex;
        if (i >= 0 && i < _edit.Sounds.Count)
        {
            var s = _edit.Sounds[i]; _soundStart.Text = s.Start.ToString("0.###", CultureInfo.CurrentCulture); _soundGain.Value = s.Gain * 100;
        }
        else _soundStart.Text = "";
        UpdateControls();
    }

    private void ApplySound()
    {
        int i = _sounds.SelectedIndex;
        if (!double.TryParse(_soundStart.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out double start) &&
            !double.TryParse(_soundStart.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out start))
        { Status("Position invalide."); return; }
        if (_edit.SetSound(i, start, _soundGain.Value / 100)) { Changed(); _sounds.SelectedIndex = i; }
        else Status("La position doit se trouver dans le montage.");
    }

    private void UpdateControls()
    {
        _play.Content = _playing ? "Pause" : "Lire";
        _play.IsEnabled = _ready && !_busy; _seek.IsEnabled = !_busy;
        _split.IsEnabled = !_busy && _edit.Parts.Count < MontageEdit.MaxParts;
        _delete.IsEnabled = !_busy && _edit.Parts.Count > 1; _undo.IsEnabled = !_busy && _edit.CanUndo; _reset.IsEnabled = !_busy;
        _add.IsEnabled = !_busy && _edit.Sounds.Count < MontageEdit.MaxSounds;
        bool selected = !_busy && _sounds.SelectedIndex >= 0;
        _applySound.IsEnabled = selected; _removeSound.IsEnabled = selected; _soundStart.IsEnabled = selected; _soundGain.IsEnabled = selected;
        _sounds.IsEnabled = !_busy; _segments.IsEnabled = !_busy;
        _preview.IsEnabled = !_busy; _export.IsEnabled = !_busy;
        _cancel.Visibility = _busy ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task RenderAsync(bool preview)
    {
        if (_busy) return;
        Pause();
        string destination;
        if (preview)
        {
            Directory.CreateDirectory(_temp); destination = Path.Combine(_temp, Guid.NewGuid().ToString("N") + ".mp4");
        }
        else
        {
            var dialog = new SaveFileDialog { Filter = "Vidéo MP4|*.mp4", DefaultExt = ".mp4", AddExtension = true, OverwritePrompt = true,
                InitialDirectory = Path.GetDirectoryName(_source), FileName = Path.GetFileNameWithoutExtension(_source) + "_montage.mp4" };
            if (dialog.ShowDialog(this) != true) return;
            destination = dialog.FileName;
            if (File.Exists(destination) || File.Exists(destination + ".tracks.m4a") || File.Exists(destination + ".mix.json"))
            { Status("Choisis un nouveau nom : aucun clip existant ne sera écrasé."); return; }
        }
        string pending = destination + "." + Guid.NewGuid().ToString("N") + ".partial";
        using var cts = new CancellationTokenSource(); _renderCancellation = cts; _busy = true; UpdateControls();
        try
        {
            var arguments = MontageRender.Build(_source, _tracks, _edit.Parts, _edit.Sounds, pending, preview);
            Status(preview ? "Création de l’aperçu avec le mix final…" : "Export en cours · réencodage vidéo et mixage audio…");
            await RunAsync(arguments, cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            File.Move(pending, destination, overwrite: false);
            if (preview)
            {
                _video.Stop(); _video.Close(); _ready = false;
                if (_previewFile is not null) { try { File.Delete(_previewFile); } catch (IOException) { } }
                _previewFile = destination; _rendered = true; _position = 0;
                _mode.Text = "APERÇU DU MONTAGE · mix et sons ajoutés inclus";
                _video.Source = new Uri(destination, UriKind.Absolute); _video.Play(); _video.Pause();
                UpdatePosition(); Status("Aperçu prêt. Clique sur Lire.");
            }
            else { _dirty = false; Status("Montage exporté : " + destination); }
        }
        catch (OperationCanceledException) { Status("Rendu annulé. Le clip original est intact."); }
        catch (Exception ex) { Status("Rendu impossible : " + ex.Message); }
        finally
        {
            try { File.Delete(pending); } catch (Exception ex) { Debug.WriteLine(ex); }
            _renderCancellation = null; _busy = false; UpdateControls();
            if (_closeAfterRender) { _closeAfterRender = false; Close(); }
        }
    }

    private static async Task RunAsync(IEnumerable<string> args, CancellationToken token)
    {
        var info = new ProcessStartInfo { FileName = FFmpegLocator.Find("ffmpeg.exe"), UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info) ?? throw new InvalidOperationException("FFmpeg indisponible.");
        var error = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync(token); }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) { }
            await process.WaitForExitAsync(); throw;
        }
        string message = await error;
        if (process.ExitCode != 0) throw new InvalidOperationException(message.Length > 1200 ? message[^1200..] : message);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_busy)
        {
            e.Cancel = true; _closeAfterRender = true; _renderCancellation?.Cancel(); return;
        }
        if (_dirty && MessageBox.Show(this, "Quitter le montage ? Les modifications non exportées seront perdues.", "ESALT Clip", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        { e.Cancel = true; return; }
        _closing = true; Pause(); base.OnClosing(e);
    }
}
