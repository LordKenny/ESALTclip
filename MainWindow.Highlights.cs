using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using ClipForge.Highlights;
using ClipForge.Helpers;

namespace ClipForge;

public partial class MainWindow
{
    private CancellationTokenSource? _demoCancellation;
    private CancellationTokenSource? _avatarCancellation;
    private DemoResult? _demoResult;
    private string? _demoPath;
    private static readonly JsonSerializerOptions DemoJson = new() { PropertyNameCaseInsensitive=true };

    private void HighlightsNav_Click(object sender,RoutedEventArgs e) =>
        ShowPage(HighlightsPage,HighlightsNav,"Highlights","Analyse tes démos CS2 et choisis le joueur.");

    private async void DemoImport_Click(object sender,RoutedEventArgs e)
    {
        if(_demoCancellation is not null||_demoRenderCancellation is not null)return;
        if(ChooseDemo("Importer une démo CS2") is string file)await ImportDemoAsync(file,null);
    }

    private string? ChooseDemo(string title)
    {
        var dialog=new Microsoft.Win32.OpenFileDialog { Title=title,Filter="Démos CS2 (*.dem)|*.dem",CheckFileExists=true };
        return dialog.ShowDialog(this)==true?dialog.FileName:null;
    }

    private async void DemoSteamImport_Click(object sender,RoutedEventArgs e)
    {
        if(_demoCancellation is not null||_demoRenderCancellation is not null)return;
        string code=DemoShareCodeText.Text.Trim();
        if(!SteamDemoImport.ValidCode(code)){DemoStatusText.Text="Code de partage CSGO invalide.";return;}
        if(Cs2DemoSession.IsGameRunning()){DemoStatusText.Text="Ferme CS2 avant de lancer cet import Steam.";return;}
        await ImportDemoAsync(null,code);
    }

    private async Task ImportDemoAsync(string? localPath,string? shareCode,string? replayUrl=null)
    {
        EditMakerNotice.Visibility=Visibility.Collapsed;
        _avatarCancellation?.Cancel();
        var cancellation=new CancellationTokenSource();
        _demoCancellation=cancellation;
        _demoResult=null;_demoPath=null;_editCaptureRequest=null;_editCaptureMode=false;
        DemoAvatarStatus.Text="";
        DemoPlayerCombo.ItemsSource=null;DemoActionsList.ItemsSource=null;
        DemoPlayerCombo.IsEnabled=false;DemoExportPlanButton.IsEnabled=false;
        UpdateDemoRenderControls();
        DemoImportButton.IsEnabled=false;DemoSteamImportButton.IsEnabled=false;DemoCancelButton.IsEnabled=true;
        DemoStatusText.Text="Analyse locale en cours…";
        DemoActionsHeading.Text="Actions détectées · analyse uniquement";
        try
        {
            string exe=Path.Combine(AppContext.BaseDirectory,"Highlights","EsaltDemoParser.exe");
            if(!File.Exists(exe))throw new FileNotFoundException("Analyseur de démos absent. Utilise le package complet ESALT Clip.");
            string input=localPath??(replayUrl is not null?await ValveReplayDownload.FetchAsync(replayUrl,message=>DemoStatusText.Text=message,cancellation.Token):await SteamDemoImport.FetchAsync(shareCode!,message=>DemoStatusText.Text=message,cancellation.Token));
            DemoStatusText.Text="Analyse locale en cours…";
            var result=await AnalyzeDemoFileAsync(input,cancellation.Token);
            ApplyDemoResult(input,result,null);
        }
        catch(OperationCanceledException){DemoStatusText.Text="Analyse annulée.";}
        catch(Exception ex){DemoStatusText.Text=ex.Message;}
        finally
        {
            _demoCancellation=null;cancellation.Dispose();
            DemoImportButton.IsEnabled=true;DemoSteamImportButton.IsEnabled=true;DemoCancelButton.IsEnabled=false;
            UpdateDemoRenderControls();
        }
    }


    private static async Task<DemoResult> AnalyzeDemoFileAsync(string input,CancellationToken token)
    {
        string exe=Path.Combine(AppContext.BaseDirectory,"Highlights","EsaltDemoParser.exe");
        if(!File.Exists(exe))throw new FileNotFoundException("Analyseur de démos absent. Utilise le package complet ESALT Clip.");
            if(new FileInfo(input).Length>4L*1024*1024*1024)throw new InvalidOperationException("Démo trop volumineuse (limite 4 Gio).");
            string output=Path.Combine(Path.GetTempPath(),"esalt-demo-"+Guid.NewGuid().ToString("N")+".json");
            try
            {
                var psi=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true};
                psi.ArgumentList.Add(input);psi.ArgumentList.Add(output);
                using var process=Process.Start(psi)??throw new InvalidOperationException("Impossible de lancer l’analyseur.");
                BackgroundProcessPriority.TryLower(process);
                var errors=BoundedToolOutput.ReadAsync(process.StandardError,8192,keepTail:true);
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromMinutes(8));
                try{await process.WaitForExitAsync(timeout.Token);}
                catch(OperationCanceledException){if(!process.HasExited)process.Kill(true);await process.WaitForExitAsync();await errors;if(!token.IsCancellationRequested)throw new TimeoutException("L’analyse a dépassé la limite de 8 minutes.");throw;}
                var error=(await errors).Text;
                if(process.ExitCode!=0||!File.Exists(output))throw new InvalidOperationException("Démo non analysée : "+error);
                if(new FileInfo(output).Length>16*1024*1024)throw new InvalidOperationException("Résultat trop volumineux.");
                await using var stream=File.OpenRead(output);
                var result=await JsonSerializer.DeserializeAsync<DemoResult>(stream,DemoJson,token)
                    ??throw new InvalidOperationException("Résultat vide.");
                token.ThrowIfCancellationRequested();
                return result;
            }
            finally{try{File.Delete(output);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }

    private void ApplyDemoResult(string input,DemoResult result,string? playerId)
    {
        EditMakerNotice.Visibility=Visibility.Collapsed;
        _avatarCancellation?.Cancel();
        _demoResult=result;_demoPath=input;
        var players=result.Players.OrderByDescending(p=>p.Kills).ThenBy(p=>p.Name).ToArray();
        DemoPlayerCombo.ItemsSource=players;
        DemoPlayerCombo.IsEnabled=players.Length>0;
        int index=Array.FindIndex(players,p=>p.Id==playerId);
        DemoPlayerCombo.SelectedIndex=index>=0?index:players.Length>0?0:-1;
        DemoStatusText.Text=$"{Path.GetFileName(input)} · {result.Players.Length} joueurs · {result.Actions.Length} actions analysées.";
        RefreshDemoAvatars();
        UpdateDemoRenderControls();
    }

    private void EditMakerMessage(string message)
    {
        EditMakerNotice.Text=message;
        EditMakerNotice.Visibility=Visibility.Visible;
        EditMakerNotice.BringIntoView();
        CaptureDiagnostics.Write("Edit Maker: "+message);
    }

    // Planning and reading cached clips do not need exclusive access to capture.
    // DemoLaunchCs2_Click still handles replay suspension and restoration for F8.
    private string? EditMakerBlocker()
    {
        if(_demoCancellation is not null)return "Analyse de la démo en cours. Attends sa fin avant d’ouvrir Edit Maker.";
        if(_demoClipCancellation is not null)return "Capture de la démo en cours. Attends la fin ou clique sur « Annuler l’export ».";
        if(_recording)return "Termine l’enregistrement manuel dans Capture avant d’ouvrir Edit Maker.";
        if(_audioTesting)return "Attends la fin du test audio avant d’ouvrir Edit Maker.";
        if(_busy)return "Une opération de capture est en cours. Réessaie dans un instant.";
        return null;
    }

    private async void OpenEditMaker_Click(object sender,RoutedEventArgs e)
    {
        if(_shutdownInProgress||_closeRequested)return;
        EditMakerNotice.Visibility=Visibility.Collapsed;
        try
        {
            if(EditMakerBlocker() is string reason){EditMakerMessage(reason);return;}
            if(_demoResult is null||!File.Exists(_demoPath))
            {
                if(_demoRenderCancellation is not null){EditMakerMessage("Termine la session CS2 pour changer de démo.");return;}
                var file=ChooseDemo("Edit Maker — choisis ta démo CS2 (.dem) pour retrouver tes captures");
                if(file is null)return;
                DemoEditMakerButton.IsEnabled=false;
                DemoEditMakerButton.Content="Analyse en cours…";
                try{await ImportDemoAsync(file,null);}
                finally{DemoEditMakerButton.Content="Edit Maker";DemoEditMakerButton.IsEnabled=true;}
                if(_shutdownInProgress||_closeRequested||!HighlightsPage.IsVisible)return;
                if(EditMakerBlocker() is string blocked){EditMakerMessage(blocked);return;}
            }
            if(_demoResult is not { } result || _demoPath is not string demo)
            {
                EditMakerMessage("Edit Maker n’a pas pu charger la démo. "+DemoStatusText.Text);
                return;
            }
            var window=new ClipForge.EditMaker.EditMakerWindow(demo,result)
                {Owner=this,WindowStartupLocation=WindowStartupLocation.CenterOwner};
            CaptureDiagnostics.Write($"Edit Maker Preview 5: open, replay={_replay.IsRunning}");
            window.ShowDialog();
            if(window.RequestedCaptures is not {Length:>0} segments)return;
            _editCaptureRequest=(demo,segments);_editCaptureMode=true;
            UpdateDemoRenderControls();
            DemoClipStatus.Text=$"EDIT MAKER NATIF · {segments.Length} segments en attente. F8 dans CS2 pour démarrer ou reprendre.";
            if(_demoRenderCancellation is null && MessageBox.Show(this,$"File Edit Maker native prête : {segments.Length} segments. Lancer CS2 maintenant ?","ESALT Edit Maker",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes)
                DemoLaunchCs2_Click(sender,e);
        }
        catch(Exception ex)
        {
            CaptureDiagnostics.Write("Edit Maker open failed: "+ex);
            EditMakerMessage("Impossible d’ouvrir Edit Maker. "+ex.Message+" (voir Diagnostics/capture.log)");
        }
    }

    private void DemoCancel_Click(object sender,RoutedEventArgs e)=>_demoCancellation?.Cancel();

    private DemoAction[] SelectedDemoActions()=>_demoResult is { } result&&DemoPlayerCombo.SelectedItem is DemoPlayer player
        ? result.Actions.Where(a=>a.PlayerId==player.Id).OrderByDescending(a=>a.Kills).ThenBy(a=>a.Round).ToArray() : [];

    private void DemoPlayerChanged(object sender,SelectionChangedEventArgs e)
    {
        if(DemoActionsList is null||DemoActionsHeading is null||DemoExportPlanButton is null)return;
        var actions=SelectedDemoActions();
        DemoActionsList.ItemsSource=actions;
        DemoActionsHeading.Text=$"{actions.Length} actions · sélectionne un highlight puis F8 dans CS2";
        DemoExportPlanButton.IsEnabled=actions.Length>0;
        DemoActionsList.SelectedIndex=actions.Length>0?0:-1;
        UpdateDemoRenderControls();
    }

    private void DemoAvatarsChanged(object sender,RoutedEventArgs e)=>RefreshDemoAvatars();
    private void DemoReloadAvatars_Click(object sender,RoutedEventArgs e)=>RefreshDemoAvatars();
    private async void RefreshDemoAvatars()
    {
        _avatarCancellation?.Cancel();
        if(_demoResult is not { } result)return;
        if(DemoAvatarsCheckBox?.IsChecked!=true)
        {
            foreach(var p in result.Players)p.Avatar=null;
            DemoAvatarStatus.Text="Photos désactivées.";
            return;
        }
        var cts=new CancellationTokenSource();_avatarCancellation=cts;
        DemoAvatarStatus.Text="Chargement des photos Steam…";
        try
        {
            await Task.WhenAll(result.Players.Take(64).Select(async p=>
            {
                var avatar=await SteamAvatarService.GetAsync(p.Id,cts.Token);
                if(!cts.IsCancellationRequested&&ReferenceEquals(_demoResult,result))p.Avatar=avatar;
            }));
            if(!cts.IsCancellationRequested&&ReferenceEquals(_demoResult,result))
            {
                int loaded=result.Players.Count(p=>p.Avatar is not null);
                DemoAvatarStatus.Text=$"{loaded}/{result.Players.Length} photos chargées."+(loaded==0?" Steam indisponible ou profils sans avatar accessible.":"");
            }
        }
        catch(OperationCanceledException){}
        finally
        {
            if(ReferenceEquals(_avatarCancellation,cts))_avatarCancellation=null;
            cts.Dispose();
        }
    }

    private async void DemoExportPlan_Click(object sender,RoutedEventArgs e)
    {
        if(DemoPlayerCombo.SelectedItem is not DemoPlayer player||_demoPath is null)return;
        var actions=SelectedDemoActions();
        var dialog=new Microsoft.Win32.SaveFileDialog{Filter="Plan de highlights (*.json)|*.json",FileName="ESALT-highlights.json"};
        if(dialog.ShowDialog(this)!=true)return;
        try
        {
            var data=JsonSerializer.Serialize(new{demo=Path.GetFileName(_demoPath),player=new{player.Id,player.Name},actions},new JsonSerializerOptions{WriteIndented=true});
            await File.WriteAllTextAsync(dialog.FileName,data);
            DemoStatusText.Text="Plan exporté. Il contient les actions, ticks et temps de la démo.";
        }
        catch(Exception ex){DemoStatusText.Text=ex.Message;}
    }
}

