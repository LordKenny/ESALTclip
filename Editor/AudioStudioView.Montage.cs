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
    private readonly Grid _segments = new() { Height = 30 };
    private readonly Canvas _soundStrip = new() { Height = 18, ClipToBounds = true };
    private readonly StackPanel _addedTracks = new();
    private readonly List<Button> _partButtons = new();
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
            if(_edit.Split(_position)){_selectedPart=index+1;Changed();}
            else _status.Text="Place le curseur à au moins 0,1 s des bords.";
        });
        _delete=MakeButton("Supprimer le segment",(_,_)=>{if(_edit is null)return;PausePlayback();if(_edit.Remove(_selectedPart))Changed();});
        _undo=MakeButton("Annuler coupe / son",(_,_)=>{if(_edit is null)return;PausePlayback();_edit.Undo();Changed();});
        _resetMontage=MakeButton("Réinitialiser montage",(_,_)=>{if(_edit is null)return;PausePlayback();_edit.Reset();_position=0;Changed();});
        foreach(var b in new[]{_split,_delete,_undo,_resetMontage})
        {b.Background=ColorBrush("#252D3E");b.Padding=new Thickness(10,4,10,4);b.Margin=new Thickness(0,0,6,3);tools.Children.Add(b);}
        panel.Children.Add(tools);
        panel.Children.Add(new TextBlock{Text="TIMELINE VIDÉO · sélectionner un segment",FontSize=10,Foreground=ColorBrush("#A99BCF"),Margin=new Thickness(0,2,0,4)});
        panel.Children.Add(_segments);_soundStrip.Background=ColorBrush("#101520");_soundStrip.Margin=new Thickness(0,4,0,0);
        _soundStrip.SizeChanged+=(_,_)=>DrawSounds();panel.Children.Add(_soundStrip);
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
        _edit=new MontageEdit(_duration);_selectedPart=0;_playingPart=0;RefreshMontage();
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
        _segments.Children.Clear();_segments.ColumnDefinitions.Clear();_partButtons.Clear();_addedTracks.Children.Clear();
        if(_edit is null){DrawSounds();UpdateButtons();return;}
        for(int i=0;i<_edit.Parts.Count;i++)
        {
            int index=i;var part=_edit.Parts[i];
            _segments.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(part.Length,GridUnitType.Star)});
            var b=MakeButton($"{i+1} · {part.Length:0.0}s",(_,_)=>{if(_edit is null||_loading||_exporting)return;_selectedPart=index;Seek(_edit.PartStart(index));PaintParts();});
            b.Margin=new Thickness(1,0,1,0);b.Padding=new Thickness(3);b.MinWidth=0;b.MinHeight=26;
            b.ToolTip=$"Source : {part.Start:0.00}s – {part.End:0.00}s";
            Grid.SetColumn(b,i);_segments.Children.Add(b);_partButtons.Add(b);
        }
        PaintParts();DrawSounds();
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
    private void PaintParts(){for(int i=0;i<_partButtons.Count;i++)_partButtons[i].Background=i==_selectedPart?_purple:ColorBrush("#342B50");}
    private void DrawSounds()
    {
        _soundStrip.Children.Clear();if(_edit is null||_edit.Duration<=0)return;
        foreach(var sound in _edit.Sounds)
        {
            if(!_sounds.TryGetValue(sound.File,out var stream))continue;
            double length=Math.Min(stream.Length/384000.0,_edit.Duration-sound.Start);
            var bar=new Border{Background=ColorBrush("#24584E"),BorderBrush=ColorBrush("#79E7BE"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(4),Height=17,Width=Math.Max(2,length/_edit.Duration*_soundStrip.ActualWidth),Child=new TextBlock{Text=_labels.GetValueOrDefault(sound.File,"Audio"),Foreground=Brushes.White,FontSize=10,Margin=new Thickness(4,0,4,0),TextTrimming=TextTrimming.CharacterEllipsis},ToolTip=$"{sound.Start:0.0}s · {length:0.0}s"};
            Canvas.SetLeft(bar,sound.Start/_edit.Duration*_soundStrip.ActualWidth);_soundStrip.Children.Add(bar);
        }
    }
    private void UpdateMontageControls(bool enabled)
    {
        if(_tools is not null)_tools.Visibility=_edit is null?Visibility.Collapsed:Visibility.Visible;
        if(_split is not null)_split.IsEnabled=enabled&&_edit is not null&&_edit.Parts.Count<MontageEdit.MaxParts;
        if(_delete is not null)_delete.IsEnabled=enabled&&(_edit?.Parts.Count??0)>1;
        if(_undo is not null)_undo.IsEnabled=enabled&&(_edit?.CanUndo??false);
        if(_resetMontage is not null)_resetMontage.IsEnabled=enabled&&_edit is not null;
        if(_import is not null)_import.IsEnabled=enabled&&_edit is not null&&_edit.Sounds.Count<MontageEdit.MaxSounds;
        if(_cancel is not null)_cancel.Visibility=_exporting||_loadCancellation is not null?Visibility.Visible:Visibility.Collapsed;
        _segments.IsEnabled=enabled;_addedTracks.IsEnabled=enabled;_trackPanel.IsEnabled=!_exporting&&!_loading&&!_closed;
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
        _sounds.Clear();_labels.Clear();_edit=null;_montageDirty=false;_sourceDuration=0;_selectedPart=0;_playingPart=0;RefreshMontage();
    }
}
