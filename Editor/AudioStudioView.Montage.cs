using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ClipForge.Editor;
using NAudio.Wave;

namespace ClipForge;

public sealed partial class AudioStudioView
{
    private MontageEdit? _edit;
    private double _sourceDuration;
    private int _selectedPart,_playingPart;
    private bool _montageDirty;
    private readonly Dictionary<string,string> _labels = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,FileStream> _sounds = new(StringComparer.OrdinalIgnoreCase);
    private readonly StudioTimeline _studioTimeline = new();
    private readonly System.Windows.Controls.Primitives.ScrollBar _timelineHorizontal = new() { Orientation = Orientation.Horizontal, SmallChange = 40 };
    private readonly System.Windows.Controls.Primitives.ScrollBar _timelineVertical = new() { Orientation = Orientation.Vertical, SmallChange = 31 };
    private int _selectedSound = -1;
    private bool _scrollSync;
    private readonly StackPanel _addedTracks = new();

    private FrameworkElement? _tools;
    private Button? _split,_delete,_undo,_resetMontage,_import,_cancel;
    private FrameworkElement BuildMontagePanel()
    {
        var panel=new StackPanel { Margin=new Thickness(0,0,0,4) };
        _tools=panel;
        var tools=new WrapPanel();
        _split=MakeButton("Scinder",(_,_)=>{
            if(_edit is null)return; PausePlayback();
            int index=_edit.Locate(_position).Index;
            if(_edit.Split(_position)){_selectedPart=index+1;_selectedSound=-1;Changed();}
            else _status.Text="Place le curseur à au moins 0,1 s des bords.";
        });
        _delete=MakeButton("Supprimer",(_,_)=>DeleteTimelineSelection());
        _undo=MakeButton("Annuler coupe / son",(_,_)=>{if(_edit is null)return;PausePlayback();_edit.Undo();_selectedSound=-1;Changed();});
        _resetMontage=MakeButton("Réinitialiser montage",(_,_)=>{if(_edit is null)return;PausePlayback();_edit.Reset();_selectedSound=-1;_position=0;Changed();});
        foreach(var b in new[]{_split,_delete,_undo,_resetMontage})
        {b.Background=ColorBrush("#252D3E");b.Padding=new Thickness(10,4,10,4);b.Margin=new Thickness(0,0,6,3);tools.Children.Add(b);}
        var zoomOut=MakeButton("−",(_,_)=>_studioTimeline.Zoom(_studioTimeline.PixelsPerSecond/1.35));
        var zoomIn=MakeButton("+",(_,_)=>_studioTimeline.Zoom(_studioTimeline.PixelsPerSecond*1.35));
        var fit=MakeButton("Ajuster",(_,_)=>_studioTimeline.Fit());
        foreach(var z in new[]{zoomOut,zoomIn,fit}){z.Background=ColorBrush("#252D3E");z.Padding=new Thickness(9,4,9,4);z.Margin=new Thickness(0,0,5,3);tools.Children.Add(z);}
        panel.Children.Add(tools);
        var frame=new Grid{Height=192,Background=ColorBrush("#101520")};
        frame.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        frame.RowDefinitions.Add(new(){Height=GridLength.Auto});
        frame.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        frame.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        frame.Children.Add(_studioTimeline);
        Grid.SetRow(_timelineHorizontal,1);frame.Children.Add(_timelineHorizontal);
        Grid.SetColumn(_timelineVertical,1);frame.Children.Add(_timelineVertical);
        _studioTimeline.ExtentsChanged+=SyncTimelineScroll;
        _timelineHorizontal.ValueChanged+=(_,_)=>{if(!_scrollSync)_studioTimeline.Scroll(_timelineHorizontal.Value,_timelineVertical.Value);};
        _timelineVertical.ValueChanged+=(_,_)=>{if(!_scrollSync)_studioTimeline.Scroll(_timelineHorizontal.Value,_timelineVertical.Value);};
        _studioTimeline.PauseRequested=PausePlayback;
        _studioTimeline.SeekRequested=Seek;
        _studioTimeline.PartSelected=i=>{_selectedPart=i;_selectedSound=-1;_studioTimeline.SetSelection(i,-1);UpdateButtons();};
        _studioTimeline.SoundSelected=i=>{_selectedSound=i;_studioTimeline.SetSelection(_selectedPart,i);UpdateButtons();};
        _studioTimeline.SoundMoved=(i,start)=>{if(_edit is not null&&i<_edit.Sounds.Count&&_edit.SetSound(i,start,_edit.Sounds[i].Gain)){_selectedSound=i;Changed();}};
        _studioTimeline.PartTrimmed=(i,left,amount)=>{if(_edit?.Trim(i,left,amount)==true){_selectedPart=i;_selectedSound=-1;Changed();}};
        _studioTimeline.DeleteRequested=DeleteTimelineSelection;
        _studioTimeline.SplitRequested=()=>_split?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        _studioTimeline.UndoRequested=()=>{if(_edit?.CanUndo==true){PausePlayback();_edit.Undo();_selectedSound=-1;Changed();}};
        _studioTimeline.TogglePlayback=()=>{if(_playing)PausePlayback();else PlayPlayback();};
        _studioTimeline.MuteRequested=i=>{if(i>=0&&i<_tracks.Count){var t=_tracks[i];t.Muted=!t.Muted;t.UpdateGain();BuildTrackControls();SchedulePreferencesSave();RefreshTimeline();}};
        panel.Children.Add(new Border{BorderBrush=ColorBrush("#30384A"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(6),ClipToBounds=true,Child=frame});
        panel.Children.Add(new TextBlock{Text="C : scinder · Suppr : retirer · Espace : lecture · Glisse les bords vidéo ou les sons",FontSize=10,Foreground=_muted,Margin=new Thickness(0,4,0,0),TextWrapping=TextWrapping.Wrap});
        panel.Visibility=Visibility.Collapsed;return panel;
    }
    private FrameworkElement CombinedTracks()
    {var stack=new StackPanel();stack.Children.Add(_trackPanel);stack.Children.Add(_addedTracks);return stack;}
    private Button CreateImportButton()
    {
        _import=MakeButton("+ Ajouter un son",async(_,_)=>{
            if(_loading||_exporting||!_ready||_closed||_edit is null)return;
            var d=new Microsoft.Win32.OpenFileDialog{Filter="Audio|*.mp3;*.wav;*.m4a;*.aac;*.flac;*.ogg;*.opus;*.wma|Tous les fichiers|*.*",CheckFileExists=true};
            if(d.ShowDialog()!=true)return;
            _loadTask=ImportAsync(d.FileName);await _loadTask;
        });return _import;
    }
    private Button CreateCancelButton()
    {
        _cancel=MakeButton("Annuler l’opération",(_,_)=>{_loadCancellation?.Cancel();_exportCancellation?.Cancel();});
        _cancel.Background=ColorBrush("#252D3E");_cancel.Visibility=Visibility.Collapsed;return _cancel;
    }
    private void InitMontage()
    {
        if(_edit is not null)return;
        _sourceDuration=_duration;
        if(!double.IsFinite(_duration)||_duration<.1||_duration>86400)return;
        _edit=new MontageEdit(_duration);_selectedPart=0;_playingPart=0;_selectedSound=-1;RefreshMontage();
    }
    private double SourceTime(double position)=>_edit?.SourceTime(position)??position;
    private bool ConfirmDiscard()=>!_montageDirty||MessageBox.Show("Le montage non exporté sera perdu. Continuer ?","ESALT Clip",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes;
    private void Changed()
    {
        if(_edit is null)return;
        _montageDirty=true;_duration=_edit.Duration;_selectedPart=Math.Clamp(_selectedPart,0,_edit.Parts.Count-1);
        _position=Math.Clamp(_position,0,_duration);_updatingTimeline=true;_timeline.Maximum=_duration;_updatingTimeline=false;
        Seek(_position);RefreshMontage();_status.Text="Montage modifié · lecture et mixage en direct.";
    }
    private void RefreshMontage()
    {
        _addedTracks.Children.Clear();
        RefreshTimeline();
        if(_edit is null){UpdateButtons();return;}
        if(_edit.Sounds.Count>0)_addedTracks.Children.Add(new TextBlock{Text="SONS IMPORTÉS · position et volume",Foreground=ColorBrush("#79E7BE"),FontSize=11,Margin=new Thickness(0,6,0,8)});
        for(int i=0;i<_edit.Sounds.Count;i++)
        {
            int index=i;var sound=_edit.Sounds[i];var row=new StackPanel();
            string title=_labels.GetValueOrDefault(sound.File,"Audio");
            row.Children.Add(new TextBlock{Text=title,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=title,Margin=new Thickness(0,0,0,6)});
            var controls=new Grid();
            foreach(var width in new[]{new GridLength(65),new GridLength(60),new GridLength(1,GridUnitType.Star),new GridLength(43),GridLength.Auto,GridLength.Auto})
                controls.ColumnDefinitions.Add(new ColumnDefinition{Width=width});
            var pos=new TextBox{Text=sound.Start.ToString("0.###",CultureInfo.CurrentCulture),Background=ColorBrush("#0B0E15"),Foreground=Brushes.White,BorderBrush=ColorBrush("#343D50"),Padding=new Thickness(4),ToolTip="Début en secondes"};
            controls.Children.Add(new TextBlock{Text="Début (s)",VerticalAlignment=VerticalAlignment.Center});Grid.SetColumn(pos,1);controls.Children.Add(pos);
            var volume=new Slider{Minimum=0,Maximum=200,Value=sound.Gain*100,Margin=new Thickness(6,0,6,0),VerticalAlignment=VerticalAlignment.Center};
            var percent=new TextBlock{Text=$"{volume.Value:0}%",VerticalAlignment=VerticalAlignment.Center,Foreground=ColorBrush("#C4B5FD")};
            volume.ValueChanged+=(_,_)=>percent.Text=$"{volume.Value:0}%";
            Grid.SetColumn(volume,2);controls.Children.Add(volume);Grid.SetColumn(percent,3);controls.Children.Add(percent);
            var apply=MakeButton("Appliquer",(_,_)=>{
                if(_edit is null||_loading||_exporting)return;
                if(!double.TryParse(pos.Text,NumberStyles.Float,CultureInfo.CurrentCulture,out var value)&&!double.TryParse(pos.Text,NumberStyles.Float,CultureInfo.InvariantCulture,out value)){_status.Text="Position invalide.";return;}
                PausePlayback();if(_edit.SetSound(index,value,volume.Value/100))Changed();else _status.Text="Le début doit se trouver dans le montage.";
            });
            var remove=MakeButton("Retirer",(_,_)=>{if(_edit is null||_loading||_exporting)return;PausePlayback();_edit.RemoveSound(index);Changed();});
            apply.Padding=remove.Padding=new Thickness(7,4,7,4);apply.Margin=remove.Margin=new Thickness(3,0,0,0);
            remove.Background=ColorBrush("#252D3E");Grid.SetColumn(apply,4);controls.Children.Add(apply);Grid.SetColumn(remove,5);controls.Children.Add(remove);
            row.Children.Add(controls);_addedTracks.Children.Add(new Border{Background=ColorBrush("#101520"),BorderBrush=ColorBrush("#31564C"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(8),Padding=new Thickness(9),Margin=new Thickness(0,0,0,7),Child=row});
        }
        UpdateButtons();
    }
    private void SyncTimelineScroll()
    {
        _scrollSync=true;
        try
        {
            _timelineHorizontal.Maximum=_studioTimeline.HorizontalMaximum;
            _timelineHorizontal.ViewportSize=_studioTimeline.HorizontalPage;
            _timelineHorizontal.LargeChange=_studioTimeline.HorizontalPage*.8;
            _timelineHorizontal.Value=_studioTimeline.OffsetX;
            _timelineVertical.Maximum=_studioTimeline.VerticalMaximum;
            _timelineVertical.ViewportSize=_studioTimeline.VerticalPage;
            _timelineVertical.LargeChange=_studioTimeline.VerticalPage*.8;
            _timelineVertical.Value=_studioTimeline.OffsetY;
        }
        finally{_scrollSync=false;}
    }
    private void RefreshTimeline()
    {
        if(_edit is null){_studioTimeline.ClearProject();return;}
        var lanes=new List<TimelineLane>();
        foreach(var t in _tracks)
            lanes.Add(new TimelineLane(t.Name,_cacheDirectory is null?null:Path.Combine(_cacheDirectory,$"track_{t.Index}.pcm"),t.Stream.Length/384000.0,t.Muted));
        for(int i=0;i<_edit.Sounds.Count;i++)
        {
            var sound=_edit.Sounds[i];
            if(_sounds.TryGetValue(sound.File,out var stream))
                lanes.Add(new TimelineLane(_labels.GetValueOrDefault(sound.File,"Audio"),sound.File,stream.Length/384000.0,sound.Gain==0,i));
        }
        if(_selectedSound>=_edit.Sounds.Count)_selectedSound=-1;
        _studioTimeline.SetProject(_edit,lanes,_selectedPart,_selectedSound);
        _studioTimeline.SetPlayhead(_position);
    }
    private void DeleteTimelineSelection()
    {
        if(_edit is null||_loading||_exporting||_closed)return;
        PausePlayback();
        if(_selectedSound>=0){_edit.RemoveSound(_selectedSound);_selectedSound=-1;Changed();}
        else if(_edit.Remove(_selectedPart))Changed();
    }
    private void UpdateMontageControls(bool enabled)
    {
        if(_tools is not null)_tools.Visibility=_edit is null?Visibility.Collapsed:Visibility.Visible;
        if(_split is not null)_split.IsEnabled=enabled&&_edit is not null&&_edit.Parts.Count<MontageEdit.MaxParts;
        if(_delete is not null)_delete.IsEnabled=enabled&&(_selectedSound>=0||(_edit?.Parts.Count??0)>1);
        if(_undo is not null)_undo.IsEnabled=enabled&&(_edit?.CanUndo??false);
        if(_resetMontage is not null)_resetMontage.IsEnabled=enabled&&_edit is not null;
        if(_import is not null)_import.IsEnabled=enabled&&_edit is not null&&_edit.Sounds.Count<MontageEdit.MaxSounds;
        if(_cancel is not null)_cancel.Visibility=_exporting||_loadCancellation is not null?Visibility.Visible:Visibility.Collapsed;
        _studioTimeline.SetEditable(enabled);_addedTracks.IsEnabled=enabled;_trackPanel.IsEnabled=!_exporting&&!_loading&&!_closed;
    }
    private async Task ImportAsync(string file)
    {
        if(_edit is null||_cacheDirectory is null||_closed)return;
        PausePlayback();var edit=_edit;
        string pcm=Path.Combine(_cacheDirectory,"sound_"+Guid.NewGuid().ToString("N")+".pcm");
        using var cts=new CancellationTokenSource();_loadCancellation=cts;_loading=true;_library.IsEnabled=false;UpdateButtons();bool committed=false;
        try
        {
            _status.Text="Importation du son…";
            await RunToolAsync("ffmpeg.exe",["-y","-hide_banner","-loglevel","error","-nostdin","-i",file,"-map","0:a:0","-vn","-ar","48000","-ac","2","-c:a","pcm_f32le","-t",_sourceDuration.ToString("0.######",CultureInfo.InvariantCulture),"-f","f32le",pcm],cts.Token);
            cts.Token.ThrowIfCancellationRequested();if(_closed||_edit!=edit)return;
            var stream=File.OpenRead(pcm);if(stream.Length<8){stream.Dispose();throw new IOException("Fichier audio vide.");}
            if(!edit.AddSound(pcm,Math.Min(_position,Math.Max(0,edit.Duration-.1)))){stream.Dispose();return;}
            _labels[pcm]=Path.GetFileName(file);_sounds[pcm]=stream;committed=true;Changed();
        }
        catch(OperationCanceledException){_status.Text="Import annulé.";}
        catch(Exception ex){_status.Text="Import impossible : "+ex.Message;}
        finally
        {
            if(!committed){try{File.Delete(pcm);}catch(Exception ex){Debug.WriteLine(ex);}}
            _loadCancellation=null;_loading=false;_library.IsEnabled=!_closed;UpdateButtons();
            if(_active&&!_closed&&_refreshPending)RefreshLibrary();
        }
    }
    private sealed class MontageProvider(MontagePcmMixer mixer):ISampleProvider
    {
        public WaveFormat WaveFormat{get;}=WaveFormat.CreateIeeeFloatWaveFormat(48000,2);
        public int Read(Span<float> buffer)=>mixer.Read(buffer);
    }
    private ISampleProvider NewMontageMixer()
    {
        var edit=_edit!;
        return new MontageProvider(new MontagePcmMixer(edit.Parts,_tracks.Select(t=>new MontagePcmMixer.Input(t.Stream,()=>t.Gain)),edit.Sounds.Select(s=>new MontagePcmMixer.Overlay(_sounds[s.File],MontagePcmMixer.Frames(s.Start),()=>(float)s.Gain)),_position));
    }
    private async Task ExportMontageAsync()
    {
        if(_edit is null||_clipPath is null||_cacheDirectory is null||_loading||_exporting||_closed)return;
        PausePlayback();
        bool edited=_edit.Parts.Count!=1||_edit.Parts[0].Start!=0||Math.Abs(_edit.Parts[0].End-_sourceDuration)>.0001||_edit.Sounds.Count>0;
        if(!edited&&_tracks.Count>0){await ExportMixAsync();return;}
        string source=_clipPath;
        var d=new Microsoft.Win32.SaveFileDialog{Title="Exporter le montage",Filter="Vidéo MP4 (*.mp4)|*.mp4",DefaultExt=".mp4",AddExtension=true,InitialDirectory=_clipsDirectory,FileName=Path.GetFileNameWithoutExtension(source)+"_montage.mp4"};
        if(d.ShowDialog()!=true)return;
        string destination=d.FileName;
        if(File.Exists(destination)||File.Exists(destination+".tracks.m4a")||File.Exists(destination+".mix.json")){_status.Text="Choisis un nouveau nom, aucun fichier existant ne sera écrasé.";return;}
        string pending=destination+"."+Guid.NewGuid().ToString("N")+".partial";
        using var cts=new CancellationTokenSource();_exportCancellation=cts;_exporting=true;_library.IsEnabled=false;UpdateButtons();
        try
        {
            SavePreferences();var tracks=_tracks.Select(t=>new SourceTrack(Path.Combine(_cacheDirectory,$"track_{t.Index}.pcm"),t.Gain)).ToArray();
            var sounds=_edit.Sounds.Select(x=>x with{RawPcm=true}).ToArray();
            var args=MontageRender.Build(source,tracks,_edit.Parts,sounds,pending);
            _status.Text="Export du montage · H.264 / AAC…";await RunToolAsync("ffmpeg.exe",args,cts.Token,TimeSpan.FromMinutes(30));
            cts.Token.ThrowIfCancellationRequested();File.Move(pending,destination,false);_montageDirty=false;_status.Text="Montage exporté : "+destination;
        }
        catch(OperationCanceledException){_status.Text="Export annulé.";}
        catch(Exception ex){_status.Text="Export impossible : "+ex.Message;}
        finally
        {
            try{File.Delete(pending);}catch(Exception ex){Debug.WriteLine(ex);}
            _exportCancellation=null;_exporting=false;_library.IsEnabled=!_closed;UpdateButtons();if(_active&&!_closed)RefreshLibrary();
        }
    }
    private void ReleaseMontage()
    {
        foreach(var stream in _sounds.Values)stream.Dispose();
        _sounds.Clear();_labels.Clear();_edit=null;_montageDirty=false;_sourceDuration=0;_selectedPart=0;_playingPart=0;_selectedSound=-1;RefreshMontage();
    }
}
