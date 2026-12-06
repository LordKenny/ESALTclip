using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace ClipForge;

public sealed class AudioStudioWindow : Window
{
    private static Brush ColorBrush(string value)
        => new SolidColorBrush(
            (Color)ColorConverter.ConvertFromString(value));

    private readonly Brush _background = ColorBrush("#14121D");
    private readonly Brush _panel = ColorBrush("#201D2C");
    private readonly Brush _purple = ColorBrush("#7950C8");
    private readonly Brush _muted = ColorBrush("#92909F");

    private readonly ListBox _library = new();
    private readonly StackPanel _trackPanel = new();
    private readonly TextBlock _title = new();
    private readonly TextBlock _status = new();
    private readonly TextBlock _time = new();

    private readonly Button _play = new();
    private readonly Button _pause = new();
    private readonly Button _stop = new();

    private readonly Slider _timeline = new();

    private readonly MediaElement _video = new()
    {
        LoadedBehavior = MediaState.Manual,
        UnloadedBehavior = MediaState.Manual,
        Stretch = Stretch.Uniform,
        IsMuted = true,
        ScrubbingEnabled = true
    };

    private readonly DispatcherTimer _timer = new()
    {
        Interval = TimeSpan.FromMilliseconds(100)
    };

    private readonly List<AudioTrack> _tracks = new();

    private WaveOut? _output;

    private string? _clipPath;
    private string? _cacheDirectory;

    private double _duration;
    private double _position;
    private double _audioStart;

    private bool _ready;
    private bool _loading;
    private bool _playing;
    private bool _updatingTimeline;
    private bool _dragging;
    private bool _buildingTracks;
    private bool _refreshingLibrary;
    private bool _refreshPending;
    private bool _closed;
    private bool _mixDirty;
    private CancellationTokenSource? _loadCancellation;
    private Task? _loadTask;
    private bool _allowClose;
    private readonly DispatcherTimer _mixSaveTimer = new()
    {
        Interval = TimeSpan.FromMilliseconds(250)
    };

    private DateTime _lastSync = DateTime.MinValue;

    private readonly string _clipsDirectory = Path.Combine(
        Environment.GetFolderPath(
            Environment.SpecialFolder.MyVideos),
        "ClipForge");

    private sealed record ClipEntry(
        string FilePath,
        string DisplayName);

    private sealed record AudioStream(
        int Index,
        string Name);

    public sealed class TrackPreference
    {
        public int Index { get; set; }
        public double Volume { get; set; } = 100;
        public bool Muted { get; set; }
    }

    private sealed class AudioTrack : IDisposable
    {
        public required int Index { get; init; }
        public required string Name { get; init; }
        public required FileStream Stream { get; init; }

        public double Volume = 100;
        public bool Muted;

        public volatile float Gain = 1f;

        public void UpdateGain()
        {
            Gain = Muted
                ? 0f
                : (float)Math.Clamp(Volume / 100.0, 0, 1);
        }

        public void Dispose()
        {
            Stream.Dispose();
        }
    }

    private sealed class LiveMixer : ISampleProvider
    {
        private readonly AudioTrack[] _inputs;
        private float[] _scratch = [];

        public WaveFormat WaveFormat { get; } =
            WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);

        public LiveMixer(IEnumerable<AudioTrack> inputs)
        {
            _inputs = inputs.ToArray();
        }

        public int Read(Span<float> buffer)
        {
            buffer.Clear();

            if (_scratch.Length < buffer.Length)
                _scratch = new float[buffer.Length];

            foreach (var track in _inputs)
            {
                float gain = track.Gain;
                if (gain == 0)
                {
                    track.Stream.Position = Math.Min(track.Stream.Length, track.Stream.Position + (long)buffer.Length * sizeof(float));
                    continue;
                }
                var samples =
                    _scratch.AsSpan(0, buffer.Length);

                samples.Clear();

                var bytes =
                    MemoryMarshal.AsBytes(samples);

                int read = track.Stream.ReadAtLeast(
                    bytes,
                    bytes.Length,
                    throwOnEndOfStream: false);

                int count = read / sizeof(float);

                for (int i = 0; i < count; i++)
                    buffer[i] += samples[i] * gain;
            }

            for (int i = 0; i < buffer.Length; i++)
            {
                buffer[i] = Math.Clamp(
                    buffer[i], -0.98f, 0.98f);
            }

            return buffer.Length;
        }
    }

    public AudioStudioWindow()
    {
        Title = "ESALT Clip - Studio";
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/ESALTClip;component/Assets/ESALT.ico"));
        Width = 1280;
        Height = 820;
        MinWidth = 900;
        MinHeight = 600;

        Background = _background;
        Foreground = Brushes.White;

        WindowStartupLocation =
            WindowStartupLocation.CenterOwner;

        // ESALT_EDITOR_THEME

        Resources.MergedDictionaries.Add(
            (ResourceDictionary)
            System.Windows.Markup.XamlReader.Parse(
"""
<ResourceDictionary
    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">

    <!-- BOUTONS -->

    <Style TargetType="{x:Type Button}">
        <Setter Property="Background" Value="#7950C8"/>
        <Setter Property="Foreground" Value="White"/>
        <Setter Property="BorderThickness" Value="0"/>
        <Setter Property="Cursor" Value="Hand"/>
        <Setter Property="MinHeight" Value="34"/>
        <Setter Property="Template">
            <Setter.Value>
                <ControlTemplate TargetType="{x:Type Button}">
                    <Border x:Name="Chrome"
                            Background="{TemplateBinding Background}"
                            CornerRadius="7"
                            Padding="{TemplateBinding Padding}">

                        <ContentPresenter x:Name="ButtonContent"
                                          HorizontalAlignment="Center"
                                          VerticalAlignment="Center"/>
                    </Border>

                    <ControlTemplate.Triggers>

                        <Trigger Property="IsMouseOver" Value="True">
                            <Setter TargetName="Chrome"
                                    Property="Opacity"
                                    Value="0.85"/>
                        </Trigger>

                        <Trigger Property="IsPressed" Value="True">
                            <Setter TargetName="Chrome"
                                    Property="Opacity"
                                    Value="0.65"/>
                        </Trigger>

                        <Trigger Property="IsEnabled" Value="False">
                            <Setter TargetName="Chrome"
                                    Property="Background"
                                    Value="#302C3D"/>
                            <Setter TargetName="ButtonContent"
                                    Property="Opacity"
                                    Value="0.45"/>
                        </Trigger>

                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- ELEMENTS DE LA BIBLIOTHEQUE -->

    <Style x:Key="EsaltClipItem"
           TargetType="{x:Type ListBoxItem}">

        <Setter Property="Foreground" Value="#E4E4E7"/>
        <Setter Property="Background" Value="Transparent"/>
        <Setter Property="Padding" Value="10,12"/>
        <Setter Property="Margin" Value="0,2"/>
        <Setter Property="HorizontalContentAlignment"
                Value="Stretch"/>

        <Setter Property="Template">
            <Setter.Value>
                <ControlTemplate TargetType="{x:Type ListBoxItem}">

                    <Border x:Name="ItemBorder"
                            Background="{TemplateBinding Background}"
                            CornerRadius="7"
                            Padding="{TemplateBinding Padding}">

                        <ContentPresenter
                            HorizontalAlignment="Stretch"
                            VerticalAlignment="Center"/>
                    </Border>

                    <ControlTemplate.Triggers>

                        <Trigger Property="IsMouseOver" Value="True">
                            <Setter TargetName="ItemBorder"
                                    Property="Background"
                                    Value="#30283E"/>
                        </Trigger>

                        <Trigger Property="IsSelected" Value="True">
                            <Setter TargetName="ItemBorder"
                                    Property="Background"
                                    Value="#493367"/>
                        </Trigger>

                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- LISTE DES CLIPS -->

    <Style TargetType="{x:Type ListBox}">

        <Setter Property="Background" Value="#201D2C"/>
        <Setter Property="Foreground" Value="White"/>
        <Setter Property="BorderThickness" Value="0"/>

        <Setter Property="ItemContainerStyle"
                Value="{StaticResource EsaltClipItem}"/>

        <Setter Property="ScrollViewer.HorizontalScrollBarVisibility"
                Value="Disabled"/>

        <Setter Property="Template">
            <Setter.Value>

                <ControlTemplate TargetType="{x:Type ListBox}">

                    <Border Background="{TemplateBinding Background}"
                            CornerRadius="8"
                            Padding="4">

                        <ScrollViewer
                            Background="Transparent"
                            BorderThickness="0"
                            Focusable="False"
                            HorizontalScrollBarVisibility="Disabled"
                            VerticalScrollBarVisibility="Auto">

                            <ItemsPresenter/>

                        </ScrollViewer>

                    </Border>

                </ControlTemplate>

            </Setter.Value>
        </Setter>
    </Style>

    <!-- BARRES DE PROGRESSION ET VOLUMES -->

    <Style x:Key="EsaltSliderButton"
           TargetType="{x:Type RepeatButton}">

        <Setter Property="Focusable" Value="False"/>

        <Setter Property="Template">
            <Setter.Value>

                <ControlTemplate TargetType="{x:Type RepeatButton}">
                    <Grid Background="Transparent">
                        <Border Background="{TemplateBinding Background}"
                                Height="5"
                                CornerRadius="2"/>
                    </Grid>
                </ControlTemplate>

            </Setter.Value>
        </Setter>
    </Style>

    <Style TargetType="{x:Type Slider}">

        <Setter Property="Height" Value="24"/>
        <Setter Property="Cursor" Value="Hand"/>

        <Setter Property="Template">
            <Setter.Value>

                <ControlTemplate TargetType="{x:Type Slider}">

                    <Grid x:Name="SliderRoot"
                          Background="Transparent">

                        <Border Background="#393345"
                                Height="5"
                                CornerRadius="2"/>

                        <Track x:Name="PART_Track"
                               Minimum="{TemplateBinding Minimum}"
                               Maximum="{TemplateBinding Maximum}"
                               Value="{Binding Value,
                                   RelativeSource={RelativeSource TemplatedParent},
                                   Mode=TwoWay}"
                               IsDirectionReversed="{TemplateBinding IsDirectionReversed}">

                            <Track.DecreaseRepeatButton>
                                <RepeatButton
                                    Style="{StaticResource EsaltSliderButton}"
                                    Background="#9B72EE"
                                    Command="{x:Static Slider.DecreaseLarge}"/>
                            </Track.DecreaseRepeatButton>

                            <Track.IncreaseRepeatButton>
                                <RepeatButton
                                    Style="{StaticResource EsaltSliderButton}"
                                    Background="Transparent"
                                    Command="{x:Static Slider.IncreaseLarge}"/>
                            </Track.IncreaseRepeatButton>

                            <Track.Thumb>
                                <Thumb Width="15" Height="15">
                                    <Thumb.Template>
                                        <ControlTemplate TargetType="{x:Type Thumb}">
                                            <Ellipse Fill="#BBA9FF"
                                                     Stroke="#7950C8"
                                                     StrokeThickness="1"/>
                                        </ControlTemplate>
                                    </Thumb.Template>
                                </Thumb>
                            </Track.Thumb>

                        </Track>

                    </Grid>

                    <ControlTemplate.Triggers>
                        <Trigger Property="IsEnabled" Value="False">
                            <Setter TargetName="SliderRoot"
                                    Property="Opacity"
                                    Value="0.35"/>
                        </Trigger>
                    </ControlTemplate.Triggers>

                </ControlTemplate>

            </Setter.Value>
        </Setter>

    </Style>

</ResourceDictionary>
"""));

        BuildInterface();

        _mixSaveTimer.Tick += (_, _) => SavePreferences();
        _timer.Tick += (_, _) => UpdatePlayback();
        _timer.Start();

        _video.MediaOpened += (_, _) =>
        {
            if (_clipPath is null)
                return;

            if (_video.NaturalDuration.HasTimeSpan)
            {
                _duration =
                    _video.NaturalDuration.TimeSpan.TotalSeconds;
            }

            if (_duration <= 0)
            {
                _status.Text = "Duree du clip inconnue.";
                return;
            }

            _ready = true;
            _position = 0;

            _updatingTimeline = true;
            _timeline.Maximum = _duration;
            _timeline.Value = 0;
            _updatingTimeline = false;

            _video.Pause();

            UpdateTime();
            UpdateButtons();

            _status.Text = _tracks.Count > 1
                ? $"{_tracks.Count} pistes independantes disponibles."
                : "Clip charge.";
        };

        _video.MediaEnded += (_, _) =>
        {
            if (!_ready)
                return;

            PausePlayback();

            _position = _duration;
            UpdateTime();
            UpdateButtons();
        };

        _video.MediaFailed += (_, e) =>
        {
            _ready = false;

            DisposeOutput();

            _playing = false;
            UpdateButtons();

            _status.Text =
                $"Erreur de lecture video : {e.ErrorException.Message}";
        };

        Closing += async (_, e) =>
        {
            if (_loading && !_allowClose)
            {
                e.Cancel = true;
                await CloseForShutdownAsync();
            }
        };

        Closed += (_, _) =>
        {
            _closed = true;
            _timer.Stop();
            _mixSaveTimer.Stop();
            _loadCancellation?.Cancel();
            if (!_loading) ReleaseClip();
        };

        RefreshLibrary();
        UpdateButtons();
    }

    private Button MakeButton(
        string text,
        RoutedEventHandler handler)
    {
        var button = new Button
        {
            Content = text,
            Background = _purple,
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(14, 9, 14, 9),
            Margin = new Thickness(0, 0, 8, 8),
            Cursor = System.Windows.Input.Cursors.Hand
        };

        button.Click += handler;

        return button;
    }

    private void BuildInterface()
    {
        var root = new Grid
        {
            Margin = new Thickness(18)
        };

        root.ColumnDefinitions.Add(
            new ColumnDefinition
            {
                Width = new GridLength(310)
            });

        root.ColumnDefinitions.Add(
            new ColumnDefinition
            {
                Width = new GridLength(1, GridUnitType.Star)
            });

        var sidebar = new DockPanel
        {
            Background = _panel,
            Margin = new Thickness(0, 0, 16, 0),
            LastChildFill = true
        };

        var header = new StackPanel
        {
            Margin = new Thickness(15)
        };

        header.Children.Add(new TextBlock
        {
            Text = "MES CLIPS",
            FontSize = 21,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 15)
        });

        header.Children.Add(
            MakeButton("Actualiser", (_, _) =>
                RefreshLibrary()));

        DockPanel.SetDock(header, Dock.Top);
        sidebar.Children.Add(header);

        _library.Background = _panel;
        _library.Foreground = Brushes.White;
        _library.BorderThickness = new Thickness(0);
        _library.Margin = new Thickness(8);
        _library.DisplayMemberPath = "DisplayName";

        _library.SelectionChanged += async (_, _) =>
        {
            if (_loading || _refreshingLibrary || _closed)
                return;

            if (_library.SelectedItem is ClipEntry entry)
            {
                _loadTask = LoadClipAsync(entry.FilePath);
                await _loadTask;
            }
        };

        sidebar.Children.Add(_library);
        root.Children.Add(sidebar);

        var main = new Grid();

        main.RowDefinitions.Add(
            new RowDefinition { Height = GridLength.Auto });

        main.RowDefinitions.Add(
            new RowDefinition
            {
                Height = new GridLength(1, GridUnitType.Star)
            });

        main.RowDefinitions.Add(
            new RowDefinition { Height = GridLength.Auto });

        main.RowDefinitions.Add(
            new RowDefinition
            {
                Height = new GridLength(230)
            });

        main.RowDefinitions.Add(
            new RowDefinition { Height = GridLength.Auto });

        _title.Text = "ESALT Clip - Audio Studio";
        _title.FontSize = 24;
        _title.FontWeight = FontWeights.Bold;
        _title.TextWrapping = TextWrapping.Wrap;
        _title.Margin = new Thickness(0, 0, 0, 15);

        main.Children.Add(_title);

        var videoBorder = new Border
        {
            Background = Brushes.Black,
            CornerRadius = new CornerRadius(8),
            Child = _video
        };

        Grid.SetRow(videoBorder, 1);
        main.Children.Add(videoBorder);

        var playback = new StackPanel
        {
            Margin = new Thickness(0, 12, 0, 12)
        };

        _timeline.Minimum = 0;
        _timeline.Maximum = 1;
        _timeline.IsMoveToPointEnabled = true;

        _timeline.PreviewMouseLeftButtonDown += (_, _) =>
        {
            _dragging = true;
        };

        _timeline.PreviewMouseLeftButtonUp += (_, _) =>
        {
            _dragging = false;

            if (_ready)
                Seek(_timeline.Value);
        };

        _timeline.ValueChanged += (_, _) =>
        {
            if (!_updatingTimeline && !_dragging && _ready)
                Seek(_timeline.Value);
        };

        playback.Children.Add(_timeline);

        var buttons = new WrapPanel
        {
            Margin = new Thickness(0, 8, 0, 0)
        };

        ConfigureButton(_play, "Lecture", (_, _) =>
            PlayPlayback());

        ConfigureButton(_pause, "Pause", (_, _) =>
            PausePlayback());

        ConfigureButton(_stop, "Arrêter", (_, _) =>
        {
            PausePlayback();
            Seek(0);
        });

        buttons.Children.Add(_play);
        buttons.Children.Add(_pause);
        buttons.Children.Add(_stop);

        _time.VerticalAlignment =
            VerticalAlignment.Center;

        _time.Margin = new Thickness(12, 0, 0, 8);

        buttons.Children.Add(_time);
        playback.Children.Add(buttons);

        Grid.SetRow(playback, 2);
        main.Children.Add(playback);

        var mixer = new DockPanel
        {
            Background = _panel
        };

        var mixerHeader = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(12)
        };

        mixerHeader.Children.Add(new TextBlock
        {
            Text = "MIXEUR AUDIO",
            FontWeight = FontWeights.Bold,
            Foreground = ColorBrush("#BBA9FF"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 20, 0)
        });

        mixerHeader.Children.Add(
            MakeButton("Réinitialiser le mixage", (_, _) =>
                ResetMix()));

        DockPanel.SetDock(mixerHeader, Dock.Top);
        mixer.Children.Add(mixerHeader);

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility =
                ScrollBarVisibility.Auto,
            Content = _trackPanel,
            Margin = new Thickness(12, 0, 12, 12)
        };

        mixer.Children.Add(scroll);

        Grid.SetRow(mixer, 3);
        main.Children.Add(mixer);

        _status.Text = "Sélectionne un clip.";
        _status.Foreground = _muted;
        _status.TextWrapping = TextWrapping.Wrap;
        _status.Margin = new Thickness(0, 12, 0, 0);

        Grid.SetRow(_status, 4);
        main.Children.Add(_status);

        Grid.SetColumn(main, 1);
        root.Children.Add(main);

        Content = root;
    }

    private void ConfigureButton(
        Button button,
        string text,
        RoutedEventHandler handler)
    {
        button.Content = text;
        button.Background = _purple;
        button.Foreground = Brushes.White;
        button.BorderThickness = new Thickness(0);
        button.Padding = new Thickness(14, 9, 14, 9);
        button.Margin = new Thickness(0, 0, 8, 8);
        button.Click += handler;
    }

    public async Task CloseForShutdownAsync()
    {
        if (_closed) return;
        _library.IsEnabled = false;
        _loadCancellation?.Cancel();
        if (_loadTask is not null)
        {
            try { await _loadTask; } catch (Exception ex) { Debug.WriteLine(ex); }
        }
        await Task.Yield();
        if (!_closed)
        {
            _allowClose = true;
            Close();
        }
    }

    public void RefreshAfterCapture() => RefreshLibrary();

    private void RefreshLibrary()
    {
        if (_closed) return;
        if (_loading)
        {
            _refreshPending = true;
            return;
        }
        _refreshingLibrary = true;
        try
        {
            Directory.CreateDirectory(_clipsDirectory);
            string? selected = _clipPath;
            var entries = new DirectoryInfo(_clipsDirectory)
                .GetFiles("*.mp4")
                .OrderByDescending(f => f.LastWriteTime)
                .Select(f => new ClipEntry(f.FullName, f.Name))
                .ToList();
            _library.ItemsSource = entries;
            _library.SelectedItem = entries.FirstOrDefault(x => x.FilePath == selected);
            if (entries.Count == 0) _status.Text = "Aucun clip enregistré.";
        }
        catch (Exception ex) { _status.Text = $"Bibliothèque : {ex.Message}"; }
        finally { _refreshingLibrary = false; }
    }

    private static string FindTool(string name) => ClipForge.Helpers.FFmpegLocator.Find(name);

    private static async Task<string> RunToolAsync(
        string tool,
        IEnumerable<string> arguments, CancellationToken token)
    {
        var info = new ProcessStartInfo
        {
            FileName = FindTool(tool),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        foreach (string argument in arguments)
            info.ArgumentList.Add(argument);

        using var process = Process.Start(info)
            ?? throw new InvalidOperationException(
                $"Impossible de lancer {tool}.");

        ClipForge.Helpers.BackgroundProcessPriority.TryLower(process);
        var stdout =
            process.StandardOutput.ReadToEndAsync();

        var stderr =
            process.StandardError.ReadToEndAsync();

        try
        {
            await process.WaitForExitAsync(token)
                .WaitAsync(TimeSpan.FromMinutes(3));
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
        {
            if (!process.HasExited)
                process.Kill(true);

            await process.WaitForExitAsync();

            if (ex is OperationCanceledException) throw;
            throw new InvalidOperationException(
                $"{tool} ne répond pas.");
        }

        string output = await stdout;
        string errors = await stderr;

        if (process.ExitCode != 0)
            throw new InvalidOperationException(errors);

        return output;
    }

    private static async Task<List<AudioStream>> ProbeAsync(
        string clip, CancellationToken token)
    {
        string json = await RunToolAsync(
            "ffprobe.exe",
            [
                "-v", "error",
                "-select_streams", "a",
                "-show_streams",
                "-of", "json",
                clip
            ], token);

        using var document =
            JsonDocument.Parse(json);

        var streams = new List<AudioStream>();

        foreach (var stream in document.RootElement
                     .GetProperty("streams").EnumerateArray())
        {
            int index =
                stream.GetProperty("index").GetInt32();

            string name =
                $"Audio {streams.Count + 1}";

            if (stream.TryGetProperty(
                    "tags", out var tags))
            {
                foreach (string key in new[]
                         {
                             "title", "name", "handler_name"
                         })
                {
                    if (tags.TryGetProperty(
                            key, out var value))
                    {
                        string? candidate =
                            value.GetString();

                        if (!string.IsNullOrWhiteSpace(candidate) && !candidate.Equals("SoundHandler", StringComparison.OrdinalIgnoreCase))
                        {
                            name = candidate;
                            break;
                        }
                    }
                }
            }

            streams.Add(new AudioStream(index, name));
        }

        // Ne pas jouer simultanement le mix complet
        // et les pistes individuelles.
        if (streams.Count > 1)
        {
            streams.RemoveAll(s =>
                s.Name.Equals(
                    "Mix complet",
                    StringComparison.OrdinalIgnoreCase));
        }

        return streams;
    }

    private async Task LoadClipAsync(string clip)
    {
        _loading = true;
        _library.IsEnabled = false;
        using var cancellation = new CancellationTokenSource();
        _loadCancellation = cancellation;
        var token = cancellation.Token;

        ReleaseClip();

        _clipPath = clip;
        _title.Text = Path.GetFileName(clip);

        _status.Text =
            "Préparation des pistes audio…";

        UpdateButtons();

        try
        {
            var streams = await ProbeAsync(clip, token);
            token.ThrowIfCancellationRequested();

            _cacheDirectory = Path.Combine(
                Path.GetTempPath(),
                "ClipForgeStudio",
                Guid.NewGuid().ToString("N"));

            Directory.CreateDirectory(
                _cacheDirectory);

            if (streams.Count > 0)
            {
                var args = new List<string>
                {
                    "-y",
                    "-hide_banner",
                    "-loglevel", "error",
                    "-i", clip
                };

                foreach (var stream in streams)
                {
                    args.AddRange(
                    [
                        "-map", $"0:{stream.Index}",
                        "-vn", "-sn", "-dn",
                        "-af",
                        "aresample=48000:async=1:first_pts=0",
                        "-ar", "48000",
                        "-ac", "2",
                        "-c:a", "pcm_f32le",
                        "-f", "f32le",
                        Path.Combine(
                            _cacheDirectory,
                            $"track_{stream.Index}.pcm")
                    ]);
                }

                await RunToolAsync("ffmpeg.exe", args, token);
                token.ThrowIfCancellationRequested();
            }

            var preferences = LoadPreferences();

            foreach (var stream in streams)
            {
                var track = new AudioTrack
                {
                    Index = stream.Index,
                    Name = stream.Name,

                    Stream = File.OpenRead(
                        Path.Combine(
                            _cacheDirectory,
                            $"track_{stream.Index}.pcm"))
                };

                var preference =
                    preferences.FirstOrDefault(
                        p => p.Index == track.Index);

                if (preference is not null)
                {
                    track.Volume = Math.Clamp(
                        preference.Volume, 0, 100);

                    track.Muted = preference.Muted;
                }

                track.UpdateGain();

                _tracks.Add(track);
            }

            BuildTrackControls();

            _video.Source = new Uri(
                clip, UriKind.Absolute);

            _video.IsMuted = true;
            _video.Pause();

            _status.Text =
                "Ouverture de la vidéo…";
        }
        catch (OperationCanceledException) { ReleaseClip(); }
        catch (Exception ex)
        {
            ReleaseClip();
            if (!_closed) _status.Text = $"Erreur : {ex.Message}";
        }
        finally
        {
            _loadCancellation = null;
            _loading = false;
            if (!_closed)
            {
                _library.IsEnabled = true;
                UpdateButtons();
                if (_refreshPending)
                {
                    _refreshPending = false;
                    RefreshLibrary();
                }
            }
        }
    }

    private List<TrackPreference> LoadPreferences()
    {
        try
        {
            string path = _clipPath + ".mix.json";

            if (File.Exists(path))
            {
                return JsonSerializer.Deserialize<
                    List<TrackPreference>>(
                    File.ReadAllText(path)) ?? [];
            }
        }
        catch
        {
        }

        return [];
    }

    private void SchedulePreferencesSave()
    {
        if (_buildingTracks || _clipPath is null) return;
        _mixDirty = true;
        _mixSaveTimer.Stop();
        _mixSaveTimer.Start();
    }

    private void SavePreferences()
    {
        _mixSaveTimer.Stop();
        if (_buildingTracks || !_mixDirty || _clipPath is null) return;

        try
        {
            string path = _clipPath + ".mix.json";

            var preferences = _tracks.Select(t =>
                new TrackPreference
                {
                    Index = t.Index,
                    Volume = t.Volume,
                    Muted = t.Muted
                }).ToList();

            string json = JsonSerializer.Serialize(
                preferences,
                new JsonSerializerOptions
                {
                    WriteIndented = true
                });

            File.WriteAllText(path + ".tmp", json);

            File.Move(path + ".tmp", path, true);

            _mixDirty = false;
            _status.Text = "Mixage sauvegardé automatiquement.";
        }
        catch (Exception ex)
        {
            _status.Text =
                $"Sauvegarde impossible : {ex.Message}";
        }
    }

    private void BuildTrackControls()
    {
        _buildingTracks = true;

        try
        {
            _trackPanel.Children.Clear();

            foreach (var track in _tracks)
            {
                var row = new Grid
                {
                    Margin = new Thickness(0, 0, 0, 12)
                };

                row.ColumnDefinitions.Add(
                    new ColumnDefinition
                    {
                        Width = new GridLength(150)
                    });

                row.ColumnDefinitions.Add(
                    new ColumnDefinition
                    {
                        Width = new GridLength(
                            1, GridUnitType.Star)
                    });

                row.ColumnDefinitions.Add(
                    new ColumnDefinition
                    {
                        Width = new GridLength(65)
                    });

                row.ColumnDefinitions.Add(
                    new ColumnDefinition
                    {
                        Width = new GridLength(115)
                    });

                var name = new TextBlock
                {
                    Text = track.Name,
                    VerticalAlignment =
                        VerticalAlignment.Center,
                    FontWeight = FontWeights.SemiBold
                };

                row.Children.Add(name);

                var slider = new Slider
                {
                    Minimum = 0,
                    Maximum = 100,
                    Value = track.Volume,
                    IsEnabled = !track.Muted,
                    Margin = new Thickness(8, 0, 8, 0),
                    VerticalAlignment =
                        VerticalAlignment.Center
                };

                Grid.SetColumn(slider, 1);
                row.Children.Add(slider);

                var volume = new TextBlock
                {
                    Text = $"{track.Volume:0}%",
                    VerticalAlignment =
                        VerticalAlignment.Center,
                    Foreground = ColorBrush("#BBA9FF")
                };

                Grid.SetColumn(volume, 2);
                row.Children.Add(volume);

                var mute = new Button
                {
                    Content = track.Muted
                        ? "Réactiver" : "Mute",

                    Background = track.Muted
                        ? ColorBrush("#963C4A")
                        : _purple,

                    Foreground = Brushes.White,
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(8)
                };

                slider.ValueChanged += (_, _) =>
                {
                    track.Volume = slider.Value;
                    track.UpdateGain();

                    volume.Text =
                        $"{track.Volume:0}%";

                    SchedulePreferencesSave();
                };

                mute.Click += (_, _) =>
                {
                    track.Muted = !track.Muted;
                    track.UpdateGain();

                    slider.IsEnabled = !track.Muted;

                    mute.Content = track.Muted
                        ? "Réactiver" : "Mute";

                    mute.Background = track.Muted
                        ? ColorBrush("#963C4A")
                        : _purple;

                    SchedulePreferencesSave();
                };

                Grid.SetColumn(mute, 3);
                row.Children.Add(mute);

                _trackPanel.Children.Add(row);
            }
        }
        finally
        {
            _buildingTracks = false;
        }
    }

    private void ResetMix()
    {
        foreach (var track in _tracks)
        {
            track.Volume = 100;
            track.Muted = false;
            track.UpdateGain();
        }

        BuildTrackControls();
        SchedulePreferencesSave();
    }

    private void PlayPlayback()
    {
        if (!_ready || _playing)
            return;

        try
        {
            if (_position >= _duration - 0.05)
                _position = 0;

            DisposeOutput();

            _video.Position =
                TimeSpan.FromSeconds(_position);

            if (_tracks.Count > 0)
            {
                long offset = (long)(
                    _position * 48000) * 8;

                foreach (var track in _tracks)
                {
                    track.Stream.Position = Math.Min(
                        offset,
                        track.Stream.Length);
                }

                var mixer = new LiveMixer(_tracks);

                _output = new WaveOut
                {
                    BufferMilliseconds = 40,
                    NumberOfBuffers = 2
                };

                _output.Init(
                    new SampleToWaveProvider(mixer));

                _audioStart = _position;

                _output.Play();
            }

            _video.Play();

            _playing = true;
            _lastSync = DateTime.UtcNow;

            UpdateButtons();
        }
        catch (Exception ex)
        {
            DisposeOutput();
            _video.Pause();

            _playing = false;
            _status.Text = ex.Message;

            UpdateButtons();
        }
    }

    private double PlaybackPosition()
    {
        if (_output is not null)
        {
            return _audioStart +
                _output.GetPosition() / 384000.0;
        }

        return _video.Position.TotalSeconds;
    }

    private void PausePlayback()
    {
        if (!_ready)
            return;

        if (_playing)
        {
            _position = Math.Clamp(
                PlaybackPosition(), 0, _duration);
        }

        _playing = false;

        DisposeOutput();

        _video.Pause();
        _video.Position =
            TimeSpan.FromSeconds(_position);

        UpdateTime();
        UpdateButtons();
    }

    private void Seek(double position)
    {
        if (!_ready)
            return;

        bool resume = _playing;

        PausePlayback();

        _position = Math.Clamp(
            position, 0, _duration);

        _video.Position =
            TimeSpan.FromSeconds(_position);

        UpdateTime();

        if (resume)
            PlayPlayback();
    }

    private void UpdatePlayback()
    {
        if (!_ready || !_playing)
            return;

        try
        {
            _position = Math.Clamp(
                PlaybackPosition(), 0, _duration);

            if (_position >= _duration - 0.025)
            {
                PausePlayback();

                _position = _duration;
                UpdateTime();

                return;
            }

            if (_output is not null &&
                DateTime.UtcNow - _lastSync >
                    TimeSpan.FromSeconds(1))
            {
                double difference = Math.Abs(
                    _video.Position.TotalSeconds -
                    _position);

                if (difference > 0.30)
                {
                    _video.Position =
                        TimeSpan.FromSeconds(_position);
                }

                _lastSync = DateTime.UtcNow;
            }

            UpdateTime();
        }
        catch (Exception ex)
        {
            _playing = false;

            DisposeOutput();
            _video.Pause();

            _status.Text =
                $"Erreur de lecture : {ex.Message}";

            UpdateButtons();
        }
    }

    private static string FormatTime(double seconds)
    {
        var time = TimeSpan.FromSeconds(
            Math.Max(0, seconds));

        return $"{(int)time.TotalMinutes:00}:{time.Seconds:00}";
    }

    private void UpdateTime()
    {
        _time.Text =
            $"{FormatTime(_position)} / {FormatTime(_duration)}";

        if (!_dragging)
        {
            _updatingTimeline = true;

            _timeline.Value = Math.Clamp(
                _position,
                _timeline.Minimum,
                _timeline.Maximum);

            _updatingTimeline = false;
        }
    }

    private void UpdateButtons()
    {
        _play.IsEnabled = _ready && !_playing;
        _pause.IsEnabled = _ready && _playing;
        _stop.IsEnabled = _ready;
        _timeline.IsEnabled = _ready;
    }

    private void DisposeOutput()
    {
        if (_output is null)
            return;

        try
        {
            _output.Stop();
        }
        finally
        {
            _output.Dispose();
            _output = null;
        }
    }

    private void ReleaseClip()
    {
        SavePreferences();
        _mixDirty = false;
        _ready = false;
        _playing = false;
        _clipPath = null;

        DisposeOutput();

        _video.Close();
        _video.Source = null;

        foreach (var track in _tracks)
            track.Dispose();

        _tracks.Clear();
        _trackPanel.Children.Clear();

        if (_cacheDirectory is not null)
        {
            try
            {
                Directory.Delete(
                    _cacheDirectory, true);
            }
            catch
            {
            }
        }

        _cacheDirectory = null;
        _duration = 0;
        _position = 0;

        UpdateTime();
        UpdateButtons();
    }
}

public partial class MainWindow
{
    private AudioStudioWindow? _audioStudioWindow;

    private void OpenAudioStudio()
    {
        if (_audioStudioWindow is not null)
        {
            _audioStudioWindow.RefreshAfterCapture();
            _audioStudioWindow.Activate();
            return;
        }

        _audioStudioWindow =
            new AudioStudioWindow
            {
                Owner = this
            };

        _audioStudioWindow.Closed += (_, _) =>
        {
            _audioStudioWindow = null;
        };

        _audioStudioWindow.Show();
    }
}


public partial class MainWindow
{
    private void OpenAudioStudio_Click(
        object sender,
        System.Windows.RoutedEventArgs e)
    {
        OpenAudioStudio();
    }
}




