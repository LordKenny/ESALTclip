using System.IO;
using System.Windows;
using ClipForge.Highlights;

namespace ClipForge;

public partial class MainWindow
{
    private CancellationTokenSource? _demoClipCancellation;
    private Task? _demoClipTask;
    private async void DemoRecordHighlight_Click(object sender,RoutedEventArgs e)
    {
        if(_demoRenderCancellation is null||_demoClipCancellation is not null||
           DemoActionsList.SelectedItem is not DemoAction action)return;
        if(_recording||_replay.IsRunning||_replayBusy||_savingClip||_busy||_audioTesting||_shutdownInProgress||_closeRequested)
        {DemoClipStatus.Text="Termine les autres captures avant l'export.";return;}
        double duration;
        try{duration=DemoClipExporter.Duration(action);}catch(Exception ex){DemoClipStatus.Text=ex.Message;return;}
        if(MessageBox.Show(this,$"Sélectionne le joueur dans la démo, place-toi 5 secondes avant l'action et mets la démo en pause. L'export sera lancé après un décompte de 5 secondes : retourne dans CS2 et reprends la lecture au démarrage. Durée : {duration:0.0}s. Le son de CS2 seul sera enregistré.","ESALT Highlights — MP4",MessageBoxButton.OKCancel,MessageBoxImage.Information)!=MessageBoxResult.OK)return;
        var cts=CancellationTokenSource.CreateLinkedTokenSource(_demoRenderCancellation.Token);
        _demoClipCancellation=cts;UpdateDemoRenderControls();
        var task=RunDemoClipAsync(action,cts.Token);_demoClipTask=task;
        try{await task;}
        finally
        {
            _demoClipTask=null;_demoClipCancellation=null;cts.Dispose();
            UpdateDemoRenderControls();
        }
    }
    private async Task RunDemoClipAsync(DemoAction action,CancellationToken token)
    {
        try
        {
            string output=await DemoClipExporter.RecordAsync(action,text=>DemoClipStatus.Text=text,token);
            DemoClipStatus.Text="MP4 sauvegardé : "+Path.GetFileName(output);
            RefreshDashboard();
            _audioStudioView?.RefreshAfterCapture();
        }
        catch(OperationCanceledException){DemoClipStatus.Text="Export annulé.";}
        catch(Exception ex){DemoClipStatus.Text=ex.Message;}
    }
    private void DemoCancelRecord_Click(object sender,RoutedEventArgs e)=>_demoClipCancellation?.Cancel();
}
