using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ClipForge.Highlights;
using NAudio.Wave;

namespace ClipForge.EditMaker;

internal sealed class EditMakerWindow : Window
{
    private readonly string _demo;
    private readonly RankedAction[] _actions;
    private readonly ListBox _list=new(){SelectionMode=SelectionMode.Extended,Height=350};
    private readonly ComboBox _player=new(),_preset=new(),_duration=new();
    private readonly TextBox _offset=new(){Text="0"};
    private readonly TextBlock _status=new(){TextWrapping=TextWrapping.Wrap};
    private readonly Button _musicButton=new(){Content="Importer musique (MP3 / WAV)"};
    private readonly Button _save=new(){Content="Exporter le projet JSON"};
    private readonly Button _render=new(){Content="Exporter MP4 natif (expérimental)"};
    private string? _music;private MusicAnalysis? _analysis;private double _musicDuration;
    private CancellationTokenSource? _analysisCts;
    private CancellationTokenSource? _renderCts;
    private ViewmodelDropSpec? _drop;
    private readonly TextBox _dropShot=new(){Text="1"};
    private readonly TextBlock _dropStatus=new(){Text="Viewmodel Drop : désactivé",TextWrapping=TextWrapping.Wrap};
    internal EditSegment[]? RequestedCaptures { get; private set; }
    private sealed record Item(RankedAction Value)
    {public override string ToString()=>$"R{Value.Action.Round} · {Value.Action.Player} · {string.Join(" / ",Value.Tags)} · score {Value.Score:0}";}
    internal EditMakerWindow(string demo,DemoResult result)
    {
        _demo=demo;Title="ESALT Clip — Edit Maker Preview 6";Width=900;Height=690;MinWidth=650;MinHeight=450;
        Background=new SolidColorBrush(Color.FromRgb(20,23,33));Foreground=Brushes.White;
        var names=result.Players.ToDictionary(p=>p.Id,p=>p.Name);
        _actions=(result.AllActions??result.Actions).Where(a=>a.KillTicks.Length>0&&double.IsFinite(a.TickRate)&&a.TickRate>=16&&a.TickRate<=256)
            .Select(a=>new EditAction(a.PlayerId,names.GetValueOrDefault(a.PlayerId,a.PlayerId),a.Round,a.TickRate,
                a.KillTicks.Select(t=>{var k=a.KillNotices.FirstOrDefault(x=>x.Tick==t);return new EditKill(t,k?.Weapon??"",k?.Headshot??false,k?.Smoke??false,k?.Penetrate??false,k?.NoScope??false);}).ToArray()))
            .Select(EditPlanning.Rank).OrderByDescending(a=>a.Score).ToArray();
        var panel=new StackPanel{Margin=new Thickness(22)};
        Content=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        panel.Children.Add(new TextBlock{Text="ESALT EDIT MAKER",FontSize=26,FontWeight=FontWeights.Bold});
        panel.Children.Add(new TextBlock{Text=$"{Path.GetFileName(demo)} · {_actions.Length} actions · "+(result.AllActions is null?"ancien parseur : réimporte pour les 1K":"match complet"),Margin=new Thickness(0,8,0,8)});
        panel.Children.Add(_player);
        // Use explicit player labels; keep IDs independent of display names.
        _player.Items.Add("Tous les joueurs");
        foreach(var p in result.Players)_player.Items.Add(p.Name+" · "+p.Id);
        _player.SelectionChanged+=(_,_)=>Filter(result);_player.SelectedIndex=0;
        panel.Children.Add(_list);
        var all=new Button{Content="Sélectionner toutes les actions affichées"};all.Click+=(_,_)=>_list.SelectAll();panel.Children.Add(all);
        var captureSelected=new Button{Content="Préparer la capture native des actions sélectionnées (expérimental)"};
        captureSelected.Click+=(_,_)=>QueueCaptures(_list.SelectedItems.Cast<Item>().Select(x=>x.Value).ToArray());panel.Children.Add(captureSelected);
        var captureAll=new Button{Content="Préparer tous les highlights affichés (expérimental)"};
        captureAll.Click+=(_,_)=>QueueCaptures(_list.Items.Cast<Item>().Select(x=>x.Value).ToArray());panel.Children.Add(captureAll);
        panel.Children.Add(_musicButton);_musicButton.Click+=Music_Click;
        panel.Children.Add(new TextBlock{Text="Style de montage"});_preset.ItemsSource=new[]{"Clean","Smooth","Aggressive","Cinematic","Phonk","Emotional"};_preset.SelectedIndex=2;panel.Children.Add(_preset);
        var effectDescription=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,3,0,6)};
        void DescribePreset()=>effectDescription.Text=_preset.SelectedIndex switch
        {
            0=>"Vidéo et musique, sans effets visuels.",
            1=>"Zooms sur le rythme, impacts doux et transitions fluides.",
            2=>"Zooms puissants sur les kills, shake, flou radial, aberration chromatique et transitions zoom.",
            3=>"Contraste cinéma, couleurs froides, vignette et transitions lentes.",
            4=>"Beats marqués, zooms prononcés, shake et séparation RVB.",
            _=>"Couleurs douces, mouvements et impacts légers."
        };
        _preset.SelectionChanged+=(_,_)=>DescribePreset();DescribePreset();panel.Children.Add(effectDescription);
        panel.Children.Add(new TextBlock{Text="Durée cible (secondes)"});_duration.ItemsSource=new[]{15,20,25,30};_duration.SelectedIndex=1;panel.Children.Add(_duration);
        panel.Children.Add(new TextBlock{Text="Début musique (secondes)"});panel.Children.Add(_offset);
        panel.Children.Add(new TextBlock{Text="Viewmodel Drop — numéro du plan sortant (1 = premier raccord)"});panel.Children.Add(_dropShot);
        var target=new Button{Content="Afficher / copier le tick à capturer"};target.Click+=(_,_)=>ShowDropTarget();panel.Children.Add(target);
        var pair=new Button{Content="Importer les deux PNG (avec / sans arme)"};pair.Click+=(_,_)=>ImportDropPair();panel.Children.Add(pair);
        var clear=new Button{Content="Désactiver Viewmodel Drop"};clear.Click+=(_,_)=>{_drop=null;_dropStatus.Text="Viewmodel Drop : désactivé";};panel.Children.Add(clear);panel.Children.Add(_dropStatus);
        panel.Children.Add(_save);_save.Click+=Save_Click;
        panel.Children.Add(_render);_render.Click+=Render_Click;
        var cancel=new Button{Content="Annuler le rendu"};cancel.Click+=(_,_)=>_renderCts?.Cancel();panel.Children.Add(cancel);panel.Children.Add(_status);
        _status.Text="Capture et rendu MP4 natifs expérimentaux. Viewmodel Drop optionnel avec PNG appariés ; POV à vérifier.";
        Closed+=(_,_)=>{_analysisCts?.Cancel();_renderCts?.Cancel();};
    }
    private void QueueCaptures(RankedAction[] actions)
    {
        if(_renderCts is not null)return;
        if(actions.Length==0){_status.Text="Sélectionne au moins une action.";return;}
        if(MessageBox.Show(this,"Capture expérimentale NVENC, sans FFmpeg. Les ticks sont vérifiés mais le POV n’est pas confirmé automatiquement : surveille CS2. Les segments sont conservés dans le cache local. Préparer la file ?","ESALT Edit Maker",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
        RequestedCaptures=EditPlanning.CapturePlan(actions);DialogResult=true;
    }
    private void Filter(DemoResult result)
    {
        int i=_player.SelectedIndex;
        _list.ItemsSource=_actions.Where(x=>i<=0||x.Action.PlayerId==result.Players[i-1].Id).Select(x=>new Item(x)).ToArray();
    }
    private async void Music_Click(object sender,RoutedEventArgs e)
    {
        var dialog=new Microsoft.Win32.OpenFileDialog{Filter="Audio (*.wav;*.mp3)|*.wav;*.mp3"};
        if(dialog.ShowDialog(this)!=true)return;
        _musicButton.IsEnabled=false;_save.IsEnabled=false;_render.IsEnabled=false;_analysis=null;_music=null;
        using var cts=new CancellationTokenSource();_analysisCts=cts;
        try
        {
            _status.Text="Analyse FFT en cours…";
            var analysis=await Task.Run(()=>
            {
                using var reader=new AudioFileReader(dialog.FileName);
                var result=MusicAnalyzer.Analyze(Mono(reader),reader.WaveFormat.SampleRate,cts.Token);
                return (result,Math.Min(300,reader.TotalTime.TotalSeconds));
            },cts.Token);
            _analysis=analysis.result;_musicDuration=analysis.Item2;_music=dialog.FileName;
            _status.Text=$"BPM estimé : {_analysis.Bpm?.ToString("0.0")??"indéterminé"} · {_analysis.Onsets.Length} transitoires · {_analysis.Beats.Length} beats. Analyse limitée aux 300 premières secondes.";
        }
        catch(OperationCanceledException){}
        catch(Exception ex){_status.Text=ex.Message;}
        finally{_analysisCts=null;_musicButton.IsEnabled=true;_save.IsEnabled=true;_render.IsEnabled=true;}
    }
    private static IEnumerable<float> Mono(AudioFileReader reader)
    {
        int channels=reader.WaveFormat.Channels;int frameBytes=checked(channels*4);var samples=new byte[frameBytes*2048];int count;
        if(reader.WaveFormat.BitsPerSample!=32||reader.WaveFormat.Encoding!=WaveFormatEncoding.IeeeFloat)throw new InvalidOperationException("Format PCM flottant requis.");
        while((count=reader.Read(samples,0,samples.Length))>0)
            for(int i=0;i+frameBytes<=count;i+=frameBytes){float sum=0;for(int j=0;j<channels;j++)sum+=BitConverter.ToSingle(samples,i+j*4);yield return sum/channels;}
    }
    private EditProject Project(bool includeDrop=true)
    {
        if(_music is null||_analysis is null)throw new InvalidOperationException("Importe une musique.");
        var actions=_list.SelectedItems.Cast<Item>().Select(x=>x.Value).ToArray();
        if(actions.Length==0)throw new InvalidOperationException("Sélectionne les actions.");
        if(!double.TryParse(_offset.Text,out double offset)||!double.IsFinite(offset)||offset<0)throw new InvalidOperationException("Offset invalide.");
        int duration=(int)_duration.SelectedItem;
        if(offset+duration>_musicDuration)throw new InvalidOperationException("Passage musical hors durée analysée.");
        string preset=(string)_preset.SelectedItem;
        var project=new EditProject(1,_demo,_music,offset,duration,preset,EditPlanning.CapturePlan(actions),EditPlanning.Timeline(actions,_analysis,offset,duration,preset))
            {BeatFrames=EditPlanning.BeatFrames(_analysis,offset,duration)};
        if(includeDrop&&_drop is { } drop)
        {
            if(drop.Target!=CurrentDropTarget(project))throw new InvalidOperationException("La timeline a changé : réimporte les références ou désactive le Drop.");
            project=project with{Drop=drop};
        }
        return project;
    }
    private ViewmodelDropTarget CurrentDropTarget(EditProject project)
    {
        if(!int.TryParse(_dropShot.Text,out int shot)||shot<1)throw new ArgumentException("Numéro du plan invalide.");
        return RenderTimeline.DropTarget(project,shot-1);
    }
    private void ShowDropTarget()
    {
        try
        {
            var target=CurrentDropTarget(Project(false));
            Clipboard.SetText("demo_gototick "+target.Tick+" 0 1");
            _dropStatus.Text=$"Round {target.Round} · joueur Steam {target.PlayerId} · tick {target.Tick} · {target.Frames/60.0:0.00}s. Commande copiée. Capture deux PNG sans bouger le tick ni le POV.";
        }
        catch(Exception ex){_dropStatus.Text=ex.Message;}
    }
    private void ImportDropPair()
    {
        try
        {
            if(_renderCts is not null)return;
            var target=CurrentDropTarget(Project(false));
            var a=new Microsoft.Win32.OpenFileDialog{Title="PNG normal : arme visible",Filter="PNG (*.png)|*.png"};
            if(a.ShowDialog(this)!=true)return;
            var b=new Microsoft.Win32.OpenFileDialog{Title="Même tick : arme masquée",Filter="PNG (*.png)|*.png"};
            if(b.ShowDialog(this)!=true)return;
            if(string.Equals(a.FileName,b.FileName,StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Deux images distinctes requises.");
            if(MessageBox.Show(this,$"Confirme le même joueur {target.PlayerId}, round {target.Round}, tick {target.Tick}, la même résolution 16:9 et un HUD identique pour les deux PNG.","Références Viewmodel Drop",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
            _drop=new(target,a.FileName,b.FileName);
            _dropStatus.Text=$"Viewmodel Drop actif · raccord {target.Shot+1} · tick {target.Tick} · {target.Frames/60.0:0.00}s. Le moteur contrôlera le masque au rendu.";
        }
        catch(Exception ex){_dropStatus.Text=ex.Message;}
    }
    private async void Save_Click(object sender,RoutedEventArgs e)
    {
        try
        {
            var project=Project();
            var dialog=new Microsoft.Win32.SaveFileDialog{Filter="Projet ESALT (*.json)|*.json",FileName="ESALT-edit.json"};
            if(dialog.ShowDialog(this)!=true)return;
            await File.WriteAllTextAsync(dialog.FileName,JsonSerializer.Serialize(project,new JsonSerializerOptions{WriteIndented=true}));
            _status.Text=$"Projet enregistré : {project.CapturePlan.Length} segments, {project.Timeline.Length} impacts planifiés.";
        }
        catch(Exception ex){_status.Text=ex.Message;}
    }
    private async void Render_Click(object sender,RoutedEventArgs e)
    {
        if(_renderCts is not null||_analysisCts is not null)return;
        if(Cs2DemoSession.IsGameRunning()){_status.Text="Ferme CS2 avant le rendu hors ligne.";return;}
        try
        {
            var project=Project();
            if(MessageBox.Show(this,"Rendu expérimental 1080p60 H.264/AAC. Vérifie le POV et la synchronisation des sources. Le Viewmodel Drop est optionnel et nécessite deux PNG valides.","ESALT Edit Maker",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
            var dialog=new Microsoft.Win32.SaveFileDialog{Filter="Vidéo MP4 (*.mp4)|*.mp4",FileName="ESALT-edit.mp4",OverwritePrompt=false};
            if(dialog.ShowDialog(this)!=true)return;
            if(File.Exists(dialog.FileName))throw new IOException("Choisis un nouveau fichier.");
            using var cts=new CancellationTokenSource();_renderCts=cts;
            _render.IsEnabled=false;_musicButton.IsEnabled=false;
            try
            {
                await NativeEditRender.RenderAsync(project,dialog.FileName,s=>_status.Text=s,cts.Token);
                _status.Text="MP4 natif sauvegardé : "+dialog.FileName;
            }
            finally{_renderCts=null;_render.IsEnabled=true;_musicButton.IsEnabled=true;}
        }
        catch(OperationCanceledException){_status.Text="Rendu annulé.";}
        catch(Exception ex){_status.Text=ex.Message;}
    }
}
