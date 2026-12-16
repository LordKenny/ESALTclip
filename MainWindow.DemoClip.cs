using System.IO;
using System.Windows;
using ClipForge.Highlights;

namespace ClipForge;

public partial class MainWindow
{
    private const int DemoConfirmHotkeyId=8014;
    private CancellationTokenSource? _demoClipCancellation;
    private Task? _demoClipTask;
    private void DemoRecordHighlight_Click(object sender,RoutedEventArgs e)
    {
        if(_demoRenderCancellation is null)return;
        if(_editCaptureMode){DemoClipStatus.Text=_editCaptureRequest is null?"File Edit Maker terminée. Prépare de nouvelles captures ou quitte le mode Edit Maker.":"File Edit Maker conservée : retourne dans CS2 puis F8.";return;}
        if(DemoActionsList.SelectedItem is not DemoAction)return;
        DemoClipStatus.Text="Retourne dans CS2. Démo chargée, console et barre de lecture masquées, appuie sur F8.";
    }
    private async Task StartAutomaticHighlightAsync()
    {
        if(await StartEditCaptureIfQueuedAsync())return;
        if(_demoRenderCancellation is null||_demoClipCancellation is not null||
           DemoActionsList.SelectedItem is not DemoAction action||
           DemoPlayerCombo.SelectedItem is not DemoPlayer player)return;
        if(_recording||_replay.IsRunning||_replayBusy||_savingClip||_busy||_audioTesting||_shutdownInProgress||_closeRequested)return;
        bool useStackedFeed=DemoStackedFeedCheckBox.IsChecked==true;
        DemoSegment[] segments;
        Cs2DemoControl control;
        try
        {
            using var game=DemoClipExporter.Game();
            if(!DemoClipExporter.IsForeground(game.Id))return;
            if(_demoResult?.Players.Count(p=>string.Equals(p.Name,player.Name,StringComparison.OrdinalIgnoreCase))!=1)
                throw new InvalidOperationException("Pseudo ambigu : sélection automatique impossible.");
            if(action.PlayerId!=player.Id)throw new InvalidOperationException("Sélectionne une action du joueur actif.");
            _=Cs2DemoControl.PlayerCommand(player.Name);
            segments=DemoSegmentPlan.Build(action);
            ClipForge.Helpers.CaptureDiagnostics.Reset("Highlights automatique");
            control=new Cs2DemoControl(game.Id);
        }
        catch(Exception ex){DemoClipStatus.Text=ex.Message;return;}
        var cts=CancellationTokenSource.CreateLinkedTokenSource(_demoRenderCancellation.Token);
        _demoClipCancellation=cts;UpdateDemoRenderControls();
        var task=RunAutomaticHighlightAsync(action,player,segments,control,useStackedFeed,cts.Token);_demoClipTask=task;
        try{await task;}
        finally
        {
            _demoClipTask=null;_demoClipCancellation=null;cts.Dispose();
            UpdateDemoRenderControls();
        }
    }
    private async Task RunAutomaticHighlightAsync(DemoAction action,DemoPlayer player,DemoSegment[] segments,Cs2DemoControl control,bool useStackedFeed,CancellationToken token)
    {
        try
        {
            string output=await DemoHighlightMontage.RenderAsync(action,player.Name,segments,control,useStackedFeed,text=>DemoClipStatus.Text=text,token);
            DemoClipStatus.Text="MP4 sauvegardé : "+Path.GetFileName(output)+" · Session conservée : Alt-Tab, choisis un autre joueur ou highlight, puis F8.";
            PlayNotificationSound();
            RefreshDashboard();
            _audioStudioView?.RefreshAfterCapture();
        }
        catch(OperationCanceledException){DemoClipStatus.Text="Export annulé. Session CS2 conservée : sélectionne une autre action puis F8." ;}
        catch(Exception ex){ClipForge.Helpers.CaptureDiagnostics.Write("Highlights: "+ex);DemoClipStatus.Text=ex.Message+" · Diagnostic : "+ClipForge.Helpers.CaptureDiagnostics.LogPath;}
    }
    private void DemoImportKillfeed_Click(object sender,RoutedEventArgs e)
    {
        if(_demoClipCancellation is not null)return;
        var dialog=new Microsoft.Win32.OpenFileDialog{Title="Sélectionner le ZIP des ressources du générateur CS2",Filter="Archives ZIP (*.zip)|*.zip",CheckFileExists=true};
        if(dialog.ShowDialog(this)!=true)return;
        try{DemoKillfeedAssets.Import(dialog.FileName);DemoKillfeedStatus.Text="Ressources locales installées. Réimporte ta démo pour le killfeed empilé.";}catch(Exception ex){DemoKillfeedStatus.Text=ex.Message;}
    }
    private void DemoCancelRecord_Click(object sender,RoutedEventArgs e)=>_demoClipCancellation?.Cancel();
}
