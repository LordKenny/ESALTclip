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

public sealed partial class AudioStudioView : UserControl
{
    // All colors below are fixed theme constants. Reuse immutable brushes.
    private static readonly Dictionary<string, Brush> ThemeBrushes = new(StringComparer.Ordinal);
    private static Brush ColorBrush(string value)
    {
        if (ThemeBrushes.TryGetValue(value, out var existing)) return existing;
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        brush.Freeze();
        ThemeBrushes.Add(value, brush);
        return brush;
    }

    private readonly Brush _background = ColorBrush("#0B0E15");
    private readonly Brush _panel = ColorBrush("#151B28");
    private readonly Brush _purple = ColorBrush("#7952E8");
    private readonly Brush _muted = ColorBrush("#9CA5B8");

    private readonly ListBox _library = new();
    private readonly StackPanel _trackPanel = new();
    private readonly TextBlock _title = new();
    private readonly TextBlock _status = new();
    private readonly TextBlock _time = new();
    private readonly TextBlock _libraryCount = new();

    private readonly Button _play = new();
    private readonly Button _pause = new();
    private readonly Button _stop = new();
    private Button? _exportButton;

    private Button? _closeClipButton;
    private CancellationTokenSource? _exportCancellation;
    private Task? _exportTask;
    private bool _exporting;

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
    private bool _active;
    private readonly DispatcherTimer _mixSaveTimer = new()
    {
        Interval = TimeSpan.FromMilliseconds(250)
    };

    private DateTime _lastSync = DateTime.MinValue;
    private int _displayedPositionSecond = -1;
    private int _displayedDurationSecond = -1;

    private readonly string _clipsDirectory = Path.Combine(
        Environment.GetFolderPath(
            Environment.SpecialFolder.MyVideos),
        "ClipForge");

    private sealed record ClipEntry(
        string FilePath,
        string DisplayName,
        string Detail,
        string Kind);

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
        private float _limiterGain = 1f;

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

            // Linked stereo peak limiter, instant attack and ~100 ms release.
            // Preserve relative gains instead of hard clipping summed tracks.
            for (int i = 0; i < buffer.Length; i += 2)
            {
                float left = float.IsFinite(buffer[i]) ? buffer[i] : 0f;
                float right = i + 1 < buffer.Length && float.IsFinite(buffer[i + 1]) ? buffer[i + 1] : 0f;
                float peak = Math.Max(Math.Abs(left), Math.Abs(right));
                float ceiling = peak > 0.95f ? 0.95f / peak : 1f;
                _limiterGain = Math.Min(ceiling, _limiterGain + (1f - _limiterGain) * 0.0002083f);
                buffer[i] = left * _limiterGain;
                if (i + 1 < buffer.Length) buffer[i + 1] = right * _limiterGain;
            }

            return buffer.Length;
        }
    }

    public AudioStudioView()
    {
        Background = _background;
        Foreground = Brushes.White;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;

        // ESALT_EDITOR_THEME

        var studioTheme = (ResourceDictionary)
            System.Windows.Markup.XamlReader.Parse(
"""
<ResourceDictionary
    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">

    <!-- BOUTONS -->

    <Style TargetType="{x:Type Button}">
        <Setter Property="Background" Value="#7952E8"/>
        <Setter Property="Foreground" Value="White"/>
        <Setter Property="BorderThickness" Value="0"/>
        <Setter Property="Cursor" Value="Hand"/>
        <Setter Property="MinHeight" Value="34"/>
        <Setter Property="Template">
            <Setter.Value>
                <ControlTemplate TargetType="{x:Type Button}">
                    <Border x:Name="Chrome"
                            Background="{TemplateBinding Background}"
                            CornerRadius="8"
                            Padding="{TemplateBinding Padding}">

                        <ContentPresenter x:Name="MotionContent"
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
                                    Value="#30384A"/>
                            <Setter TargetName="MotionContent"
                                    Property="Opacity"
                                    Value="0.45"/>
                        </Trigger>

                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <DataTemplate x:Key="ClipRowTemplate">
        <Grid>
            <Grid.ColumnDefinitions><ColumnDefinition Width="34"/><ColumnDefinition Width="*"/></Grid.ColumnDefinitions>
            <Border Width="28" Height="34" VerticalAlignment="Center" HorizontalAlignment="Left" CornerRadius="6" Background="#342B50">
                <TextBlock Text="&#xE714;" FontFamily="Segoe MDL2 Assets" FontSize="15" Foreground="#C4B5FD" HorizontalAlignment="Center" VerticalAlignment="Center"/>
            </Border>
            <StackPanel Grid.Column="1">
                <TextBlock Text="{Binding Kind}" FontSize="11" FontWeight="SemiBold" Foreground="#C4B5FD"/>
                <TextBlock Text="{Binding DisplayName}" FontSize="12" TextTrimming="CharacterEllipsis" Foreground="#E9EDF7" Margin="0,2,0,2"/>
                <TextBlock Text="{Binding Detail}" FontSize="10" TextTrimming="CharacterEllipsis" Foreground="#9CA5B8"/>
            </StackPanel>
        </Grid>
    </DataTemplate>

    <!-- ELEMENTS DE LA BIBLIOTHEQUE -->

    <Style x:Key="EsaltClipItem"
           TargetType="{x:Type ListBoxItem}">

        <Setter Property="Foreground" Value="#E9EDF7"/>
        <Setter Property="ToolTip" Value="{Binding DisplayName}"/>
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
                            CornerRadius="8"
                            Padding="{TemplateBinding Padding}">
                        <Border.Resources>
                            <Style TargetType="{x:Type TextBlock}">
                                <Setter Property="TextTrimming" Value="CharacterEllipsis"/>
                            </Style>
                        </Border.Resources>

                        <ContentPresenter x:Name="MotionContent"
                            HorizontalAlignment="Stretch"
                            VerticalAlignment="Center"/>
                    </Border>

                    <ControlTemplate.Triggers>

                        <Trigger Property="IsMouseOver" Value="True">
                            <Setter TargetName="ItemBorder"
                                    Property="Background"
                                    Value="#242C3D"/>
                        </Trigger>

                        <Trigger Property="IsSelected" Value="True">
                            <Setter TargetName="ItemBorder"
                                    Property="Background"
                                    Value="#403366"/>
                        </Trigger>

                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- LISTE DES CLIPS -->

    <Style TargetType="{x:Type ListBox}">

        <Setter Property="Background" Value="#151B28"/>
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
                            VerticalScrollBarVisibility="Auto"
                            CanContentScroll="True">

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

                        <Border Background="#30384A"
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
                                    Background="#9576F3"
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
                                            <Ellipse Fill="#C4B5FD"
                                                     Stroke="#7952E8"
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
""");
        Resources.MergedDictionaries.Add(studioTheme);
        var motionButtonStyle = new Style(typeof(Button), (Style)studioTheme[typeof(Button)]);
        motionButtonStyle.Setters.Add(new Setter(MenuMotion.InteractiveProperty, true));
        Resources[typeof(Button)] = motionButtonStyle;
        _library.ItemContainerStyle = (Style)studioTheme["EsaltClipItem"];
        VirtualizingPanel.SetIsVirtualizing(_library, true);
        VirtualizingPanel.SetVirtualizationMode(_library, VirtualizationMode.Recycling);
        ScrollViewer.SetCanContentScroll(_library, true);

        BuildInterface();

        _mixSaveTimer.Tick += (_, _) => SavePreferences();
        _timer.Tick += (_, _) => UpdatePlayback();

        _video.MediaOpened += (_, _) =>
        {
            if (_closed || _clipPath is null)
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
            InitMontage();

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
            if (!_ready || !_playing) return;
            if (_edit is not null && _output is not null && PlaybackPosition() < _duration - .15) return;
            PausePlayback();

            _position = _duration;
            UpdateTime();
            UpdateButtons();
        };

        _video.MediaFailed += (_, e) =>
        {
            if (_closed || _clipPath is null) return;
            _ready = false;

            DisposeOutput();

            _playing = false;
            UpdateButtons();

            _status.Text =
                $"Erreur de lecture video : {e.ErrorException.Message}";
        };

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
            Margin = new Thickness(0)
        };

        root.ColumnDefinitions.Add(
            new ColumnDefinition
            {
                Width = new GridLength(0.9, GridUnitType.Star),
                MinWidth = 185,
                MaxWidth = 270
            });

        root.ColumnDefinitions.Add(
            new ColumnDefinition
            {
                Width = new GridLength(2, GridUnitType.Star)
            });

        var sidebar = new DockPanel
        {
            Background = Brushes.Transparent,
            LastChildFill = true
        };

        var header = new StackPanel
        {
            Margin = new Thickness(15)
        };

        header.Children.Add(new TextBlock
        {
            Text = "Tous les clips",
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 4)
        });

        _libraryCount.Text = "0 clip";
        _libraryCount.Foreground = _muted;
        _libraryCount.FontSize = 11;
        _libraryCount.Margin = new Thickness(0, 0, 0, 14);
        header.Children.Add(_libraryCount);
        var refresh = MakeButton("Actualiser la liste", (_, _) => RefreshLibrary());
        refresh.Background = ColorBrush("#252D3E");
        refresh.Margin = new Thickness(0);
        header.Children.Add(refresh);

        DockPanel.SetDock(header, Dock.Top);
        sidebar.Children.Add(header);

        _library.Background = _panel;
        _library.Foreground = Brushes.White;
        _library.BorderThickness = new Thickness(0);
        _library.Margin = new Thickness(8);
        _library.ItemTemplate = (DataTemplate)Resources["ClipRowTemplate"];

        _library.SelectionChanged += async (_, _) =>
        {
            if (!_active || _loading || _exporting || _refreshingLibrary || _closed)
                return;

            if (_library.SelectedItem is ClipEntry entry)
            {
                if (!ConfirmDiscard())
                {
                    _refreshingLibrary = true;
                    try { _library.SelectedItem = (_library.ItemsSource as IEnumerable<ClipEntry>)?.FirstOrDefault(c => c.FilePath == _clipPath); }
                    finally { _refreshingLibrary = false; }
                    return;
                }
                _loadTask = LoadClipAsync(entry.FilePath);
                await _loadTask;
            }
        };

        sidebar.Children.Add(_library);
        root.Children.Add(new Border
        {
            Background = _panel,
            BorderBrush = ColorBrush("#252D3E"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Margin = new Thickness(0, 0, 14, 0),
            Child = sidebar
        });

        var main = new Grid();

        main.RowDefinitions.Add(
            new RowDefinition { Height = GridLength.Auto });

        main.RowDefinitions.Add(
            new RowDefinition
            {
                Height = new GridLength(3, GridUnitType.Star),
                MinHeight = 85
            });

        main.RowDefinitions.Add(
            new RowDefinition { Height = GridLength.Auto });

        main.RowDefinitions.Add(
            new RowDefinition
            {
                Height = new GridLength(2, GridUnitType.Star),
                MinHeight = 132
            });

        main.RowDefinitions.Add(
            new RowDefinition { Height = GridLength.Auto });

        _title.Text = "Sélectionne un moment";
        _title.FontSize = 18;
        _title.FontWeight = FontWeights.SemiBold;
        _title.TextTrimming = TextTrimming.CharacterEllipsis;
        _title.Margin = new Thickness(0, 0, 0, 15);

        var previewHeader = new StackPanel();
        previewHeader.Children.Add(new TextBlock
        {
            Text = "02   /   STUDIO DE CLIPS",
            FontSize = 11,
            Foreground = ColorBrush("#A99BCF"),
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 5)
        });
        previewHeader.Children.Add(_title);
        main.Children.Add(previewHeader);

        var videoBorder = new Border
        {
            Background = ColorBrush("#080A10"),
            BorderBrush = ColorBrush("#30384A"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(4),
            ClipToBounds = true,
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

        ConfigureButton(_play, "Lire", (_, _) =>
            PlayPlayback());

        ConfigureButton(_pause, "Pause", (_, _) =>
            PausePlayback());

        ConfigureButton(_stop, "Arrêter", (_, _) =>
        {
            PausePlayback();
            Seek(0);
        });

        _pause.Background = ColorBrush("#252D3E");
        _stop.Background = ColorBrush("#252D3E");
        buttons.Children.Add(_play);
        buttons.Children.Add(_pause);
        buttons.Children.Add(_stop);
        _closeClipButton = MakeButton("Fermer le clip", (_, _) =>
        {
            if (_loading || _exporting || _closed || !ConfirmDiscard()) return;
            ReleaseClip();
            _library.SelectedItem = null;
            _status.Text = "Lecteur libéré. Sélectionne un clip.";
        });
        _closeClipButton.Background = ColorBrush("#252D3E");
        buttons.Children.Add(_closeClipButton);

        _time.VerticalAlignment =
            VerticalAlignment.Center;

        _time.Margin = new Thickness(12, 0, 0, 8);

        buttons.Children.Add(_time);
        playback.Children.Add(buttons);
        playback.Children.Add(BuildMontagePanel());

        Grid.SetRow(playback, 2);
        main.Children.Add(playback);

        var mixer = new DockPanel
        {
            Background = _panel
        };

        var mixerHeader = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(12)
        };

        mixerHeader.Children.Add(new TextBlock
        {
            Text = "03   /   MIXEUR AUDIO",
            FontWeight = FontWeights.Bold,
            Foreground = ColorBrush("#C4B5FD"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 20, 0)
        });

        var reset = MakeButton("Réinitialiser", (_, _) => ResetMix());
        reset.Background = ColorBrush("#252D3E");
        mixerHeader.Children.Add(reset);

        _exportButton = MakeButton("Exporter MP4", async (_, _) =>
        {
            if (_exporting || !_ready || _closed) return;
            _exportTask = ExportMontageAsync();
            await _exportTask;
        });
        mixerHeader.Children.Add(_exportButton);
        mixerHeader.Children.Add(CreateImportButton());
        mixerHeader.Children.Add(CreateCancelButton());
        DockPanel.SetDock(mixerHeader, Dock.Top);
        mixer.Children.Add(mixerHeader);

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility =
                ScrollBarVisibility.Auto,
            Content = CombinedTracks(),
            Margin = new Thickness(12, 0, 12, 12)
        };

        mixer.Children.Add(scroll);

        var mixerCard = new Border
        {
            Background = _panel,
            BorderBrush = ColorBrush("#252D3E"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Child = mixer
        };
        mixer.Background = Brushes.Transparent;
        Grid.SetRow(mixerCard, 3);
        main.Children.Add(mixerCard);

        _status.Text = "Sélectionne un clip.";
        _status.Foreground = _muted;
        _status.TextWrapping = TextWrapping.Wrap;
        _status.Margin = new Thickness(0, 12, 0, 0);

        Grid.SetRow(_status, 4);
        main.Children.Add(_status);

        // Preserve the preview and mixer on small windows; the editor can scroll vertically.
        var workspace = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = main };
        main.Height = 650;
        workspace.SizeChanged += (_, _) => main.Height = Math.Max(650, workspace.ActualHeight);
        Grid.SetColumn(workspace, 1);
        root.Children.Add(workspace);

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

    public void ActivatePage()
    {
        if (_closed || _active) return;
        _active = true;
        RefreshLibrary();
    }

    public void DeactivatePage()
    {
        if (_closed || !_active) return;
        _active = false;
        _dragging = false;
        _timer.Stop();
        try
        {
            if (_playing) PausePlayback();
        }
        catch (Exception ex)
        {
            _playing = false;
            try { DisposeOutput(); } catch (Exception error) { Debug.WriteLine(error); }
            _video.Pause();
            UpdateButtons();
            Debug.WriteLine(ex);
        }
        finally
        {
            SavePreferences();
        }
    }

    internal bool BlocksSoftwareUpdate => _loading || _exporting || _clipPath is not null;

    public async Task CloseForShutdownAsync()
    {
        if (_closed) return;
        _closed = true;
        _active = false;
        _timer.Stop();
        _mixSaveTimer.Stop();
        _library.IsEnabled = false;
        _loadCancellation?.Cancel();
        _exportCancellation?.Cancel();
        if (_exportTask is not null)
        {
            try { await _exportTask; } catch (Exception ex) { Debug.WriteLine(ex); }
        }
        if (_loadTask is not null)
        {
            try { await _loadTask; } catch (Exception ex) { Debug.WriteLine(ex); }
        }
        ReleaseClip();
    }

    public void RefreshAfterCapture()
    {
        if (_active && !_closed) RefreshLibrary();
    }

    private void RefreshLibrary()
    {
        if (_closed) return;
        if (_loading || _exporting)
        {
            _refreshPending = true;
            return;
        }
        _refreshPending = false;
        _refreshingLibrary = true;
        try
        {
            Directory.CreateDirectory(_clipsDirectory);
            string? selected = _clipPath;
            var entries = new DirectoryInfo(_clipsDirectory)
                .GetFiles("*.mp4")
                .OrderByDescending(f => f.LastWriteTime)
                .Select(f => new ClipEntry(f.FullName, f.Name,
                    $"{f.LastWriteTime:dd/MM HH:mm} · {f.Length / (1024d * 1024):0.0} Mo",
                    f.Name.StartsWith("Replay_", StringComparison.OrdinalIgnoreCase) ? "REPLAY" : "VIDÉO"))
                .ToList();
            // Preserve item containers, scroll position and selection if nothing changed.
            if (_library.ItemsSource is not IEnumerable<ClipEntry> previous || !previous.SequenceEqual(entries))
            {
                _library.ItemsSource = entries;
                _libraryCount.Text = $"{entries.Count} clip{(entries.Count == 1 ? "" : "s")}";
                _library.SelectedItem = entries.FirstOrDefault(x => x.FilePath == selected);
            }
            if (entries.Count == 0) _status.Text = "Aucun clip enregistré.";
        }
        catch (Exception ex) { _status.Text = $"Bibliothèque : {ex.Message}"; }
        finally { _refreshingLibrary = false; }
    }

    private static string FindTool(string name) => ClipForge.Helpers.FFmpegLocator.Find(name);

    private static async Task<string> RunToolAsync(
        string tool,
        IEnumerable<string> arguments, CancellationToken token, TimeSpan? timeout = null)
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

        var stdout =
            process.StandardOutput.ReadToEndAsync();

        var stderr =
            process.StandardError.ReadToEndAsync();

        try
        {
            await process.WaitForExitAsync(token)
                .WaitAsync(timeout ?? TimeSpan.FromMinutes(3));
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
        _title.ToolTip = _title.Text;

        _status.Text =
            "Préparation des pistes audio…";

        UpdateButtons();

        try
        {
            string audioSource = File.Exists(clip + ".tracks.m4a") ? clip + ".tracks.m4a" : clip;
            var streams = await ProbeAsync(audioSource, token);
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
                    "-i", audioSource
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
                if (_refreshPending && _active)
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
                        Width = new GridLength(112)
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
                        Width = new GridLength(48)
                    });

                row.ColumnDefinitions.Add(
                    new ColumnDefinition
                    {
                        Width = new GridLength(86)
                    });

                var name = new TextBlock
                {
                    Text = track.Name,
                    ToolTip = track.Name,
                    TextTrimming = TextTrimming.CharacterEllipsis,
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
                    Foreground = ColorBrush("#C4B5FD")
                };

                Grid.SetColumn(volume, 2);
                row.Children.Add(volume);

                var mute = new Button
                {
                    Content = track.Muted
                        ? "Réactiver" : "Muet",

                    Background = track.Muted
                        ? ColorBrush("#923F52")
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
                        ? "Réactiver" : "Muet";

                    mute.Background = track.Muted
                        ? ColorBrush("#923F52")
                        : _purple;

                    SchedulePreferencesSave();
                    RefreshTimeline();
                };

                Grid.SetColumn(mute, 3);
                row.Children.Add(mute);

                row.Margin = new Thickness(0);
                _trackPanel.Children.Add(new Border
                {
                    Background = ColorBrush("#101520"),
                    BorderBrush = ColorBrush("#252D3E"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(9, 7, 9, 7),
                    Margin = new Thickness(0, 0, 0, 7),
                    Child = row
                });
            }
        }
        finally
        {
            _buildingTracks = false;
        }
    }

    private async Task ExportMixAsync()
    {
        if (_clipPath is null || _cacheDirectory is null || _tracks.Count == 0) return;
        string clip = _clipPath;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Enregistrer le clip avec le mixage actuel",
            Filter = "Vidéo MP4 (*.mp4)|*.mp4",
            DefaultExt = ".mp4", AddExtension = true,
            InitialDirectory = _clipsDirectory,
            FileName = Path.GetFileNameWithoutExtension(clip) + "_mix.mp4",
            OverwritePrompt = true
        };
        if (dialog.ShowDialog() != true) return;
        string destination = dialog.FileName;
        if (string.Equals(Path.GetFullPath(clip), Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase) || File.Exists(destination + ".tracks.m4a"))
        {
            _status.Text = "Choisis un nouveau fichier pour préserver les pistes originales.";
            return;
        }
        string pending = destination + "." + Guid.NewGuid().ToString("N") + ".partial";
        using var cancellation = new CancellationTokenSource();
        _exportCancellation = cancellation;
        _exporting = true;
        _library.IsEnabled = false;
        UpdateButtons();
        try
        {
            SavePreferences();
            var args = new List<string> { "-y", "-hide_banner", "-loglevel", "error", "-i", clip };
            var filters = new List<string>();
            var inputs = new List<string>();
            for (int i = 0; i < _tracks.Count; i++)
            {
                var track = _tracks[i];
                // Reopen the read-only PCM cache in FFmpeg; playback may continue independently.
                args.AddRange(["-f", "f32le", "-ar", "48000", "-ac", "2", "-i", Path.Combine(_cacheDirectory, $"track_{track.Index}.pcm")]);
                string gain = track.Gain.ToString(System.Globalization.CultureInfo.InvariantCulture);
                filters.Add($"[{i + 1}:a]volume={gain}[a{i}]");
                inputs.Add($"[a{i}]");
            }
            filters.Add(string.Concat(inputs) + $"amix=inputs={inputs.Count}:duration=longest:normalize=0,alimiter=limit=0.95:level=0:latency=1,apad[mix]");
            args.AddRange(["-filter_complex", string.Join(";", filters), "-map", "0:v:0", "-map", "[mix]", "-c:v", "copy", "-c:a", "aac", "-b:a", "320k", "-ar", "48000", "-ac", "2", "-shortest", "-movflags", "+faststart", "-f", "mp4", pending]);
            _status.Text = "Export du mixage en cours — vidéo copiée sans réencodage…";
            await RunToolAsync("ffmpeg.exe", args, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            File.Move(pending, destination, overwrite: true);
            _status.Text = "MP4 mixé enregistré : " + destination;
        }
        catch (OperationCanceledException) { _status.Text = "Export annulé."; }
        catch (Exception ex) { _status.Text = "Export impossible : " + ex.Message; }
        finally
        {
            try { File.Delete(pending); } catch (IOException) { }
            _exportCancellation = null;
            _exporting = false;
            _library.IsEnabled = !_closed;
            UpdateButtons();
            if (_active && !_closed) RefreshLibrary();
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
        RefreshTimeline();
    }

    private void PlayPlayback()
    {
        if (!_active || _closed || !_ready || _playing || _loading || _exporting)
            return;

        try
        {
            if (_position >= _duration - 0.05)
                _position = 0;

            DisposeOutput();

            _video.Position = TimeSpan.FromSeconds(SourceTime(_position));
            _playingPart = _edit?.Locate(_position).Index ?? 0;
            if (_edit is not null || _tracks.Count > 0)
            {
                ISampleProvider mixer;
                if (_edit is not null) mixer = NewMontageMixer();
                else
                {
                    foreach (var t in _tracks) t.Stream.Position = Math.Min((long)(_position * 48000) * 8, t.Stream.Length);
                    mixer = new LiveMixer(_tracks);
                }
                _output = new WaveOut { BufferMilliseconds = 40, NumberOfBuffers = 2 };
                _output.Init(new SampleToWaveProvider(mixer));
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
        _video.Position = TimeSpan.FromSeconds(SourceTime(_position));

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

        _video.Position = TimeSpan.FromSeconds(SourceTime(_position));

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

            if (_output is not null)
            {
                int part = _edit?.Locate(_position).Index ?? 0;
                double target = SourceTime(_position);
                bool cut = part != _playingPart;
                if (cut || DateTime.UtcNow - _lastSync > TimeSpan.FromSeconds(1))
                {
                    if (cut || Math.Abs(_video.Position.TotalSeconds - target) > .25)
                        _video.Position = TimeSpan.FromSeconds(target);
                    _playingPart = part;
                    _lastSync = DateTime.UtcNow;
                }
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
        _studioTimeline.SetPlayhead(_position);
        int positionSecond = (int)Math.Max(0, _position);
        int durationSecond = (int)Math.Max(0, _duration);
        if (positionSecond != _displayedPositionSecond || durationSecond != _displayedDurationSecond)
        {
            _displayedPositionSecond = positionSecond;
            _displayedDurationSecond = durationSecond;
            _time.Text = $"{FormatTime(_position)} / {FormatTime(_duration)}";
        }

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
        bool needsTimer = _active && !_closed && _ready && _playing;
        if (needsTimer && !_timer.IsEnabled) _timer.Start();
        else if (!needsTimer && _timer.IsEnabled) _timer.Stop();
        bool canEdit = _ready && !_loading && !_exporting && !_closed;
        _play.IsEnabled = canEdit && !_playing;
        _pause.IsEnabled = canEdit && _playing;
        _stop.IsEnabled = canEdit;
        _timeline.IsEnabled = canEdit;
        if (_closeClipButton is not null) _closeClipButton.IsEnabled = _clipPath is not null && !_loading && !_exporting && !_closed;
        if (_exportButton is not null) _exportButton.IsEnabled = canEdit && _edit is not null;
        UpdateMontageControls(canEdit);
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
        _title.Text = "Sélectionne un moment";
        _title.ToolTip = null;

        DisposeOutput();

        _video.Close();
        _video.Source = null;
        ReleaseMontage();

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
