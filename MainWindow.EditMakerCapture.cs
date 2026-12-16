using System.IO;
using System.Windows;
using System.Windows.Controls;
using ClipForge.EditMaker;
using ClipForge.Highlights;
using ClipForge.Helpers;

namespace ClipForge;

public partial class MainWindow
{
    private (string Demo,EditSegment[] Segments)? _editCaptureRequest;
    private bool _editCaptureMode;
    private void LeaveEditCaptureMode_Click(object sender,RoutedEventArgs e)
    {
        if(_demoClipCancellation is not null)return;
        _editCaptureRequest=null;_editCaptureMode=false;
        DemoClipStatus.Text="Mode Highlight classique. Sélectionne une action puis F8 dans CS2.";
        UpdateDemoRenderControls();
    }
    private async Task<bool> StartEditCaptureIfQueuedAsync()
    {
        if(_editCaptureRequest is not { } request)
        {
            if(_editCaptureMode){DemoClipStatus.Text="File Edit Maker terminée ou vide : prépare de nouvelles captures. Aucun fallback FFmpeg.";return true;}
            return false;
        }
        if(_demoRenderCancellation is null){DemoClipStatus.Text="Lance la session CS2 depuis ESALT avant F8.";return true;}
        if(_demoClipCancellation is not null)return true;
        if(_recording||_replay.IsRunning||_replayBusy||_savingClip||_busy||_audioTesting||_shutdownInProgress||_closeRequested){DemoClipStatus.Text="Capture occupée : termine les autres opérations avant F8.";return true;}
        if(!string.Equals(request.Demo,_demoPath,StringComparison.OrdinalIgnoreCase)||_demoResult is not { } result)
        {_editCaptureRequest=null;DemoClipStatus.Text="Démo changée : sélectionne à nouveau les captures.";return true;}
        if(DemoRenderResolution.SelectedItem is not ComboBoxItem item||item.Tag is not string resolution)return true;
        var sizes=resolution.Split('x');if(sizes.Length!=2||!int.TryParse(sizes[0],out int width)||!int.TryParse(sizes[1],out int height))return true;
        try
        {
            using var game=DemoClipExporter.Game();
            if(!DemoClipExporter.IsForeground(game.Id))return true;
            CaptureDiagnostics.Reset("Edit Maker native queue");
            CaptureDiagnostics.Write($"Edit Maker: F8 received, {request.Segments.Length} segments, profile {width}x{height}");
            var control=new Cs2DemoControl(game.Id);
            var names=result.Players.ToDictionary(p=>p.Id,p=>p.Name);
            foreach(var segment in request.Segments)
            {
                if(!names.TryGetValue(segment.PlayerId,out var name)||result.Players.Count(p=>string.Equals(p.Name,name,StringComparison.OrdinalIgnoreCase))!=1)
                    throw new InvalidOperationException("Pseudo absent ou ambigu.");
                _=Cs2DemoControl.PlayerCommand(name);
            }
            using var cts=CancellationTokenSource.CreateLinkedTokenSource(_demoRenderCancellation.Token);
            _demoClipCancellation=cts;UpdateDemoRenderControls();
            var task=RunEditCaptureQueueAsync(request.Demo,request.Segments,names,new(width,height),control,cts.Token);
            _demoClipTask=task;
            try{await task;_editCaptureRequest=null;}
            finally{_demoClipTask=null;_demoClipCancellation=null;UpdateDemoRenderControls();}
        }
        catch(OperationCanceledException){DemoClipStatus.Text="File suspendue. F8 reprend les séquences manquantes.";}
        catch(Exception ex){CaptureDiagnostics.Write("Edit Maker queue: "+ex);DemoClipStatus.Text=ex.Message+" · F8 pour reprendre après correction. Voir Diagnostics.";}
        return true;
    }
    private async Task RunEditCaptureQueueAsync(string demo,EditSegment[] segments,Dictionary<string,string> names,CacheProfile profile,Cs2DemoControl control,CancellationToken token)
    {
        DemoClipStatus.Text="Identification de la démo pour le cache…";
        string hash=await CaptureCache.HashAsync(demo,token);
        var cache=new CaptureCache(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ClipForge","EditCaptureCache"),hash,profile);
        for(int i=0;i<segments.Length;i++)
        {
            token.ThrowIfCancellationRequested();
            var s=segments[i];
            if(await cache.IsReadyAsync(s,token)){DemoClipStatus.Text=$"Edit Maker {i+1}/{segments.Length} · cache réutilisé";continue;}
            string pending=cache.Temporary(s);
            try
            {
                await NativeEditCapture.RecordAsync(s,names[s.PlayerId],profile,pending,control,text=>DemoClipStatus.Text=$"Edit Maker {i+1}/{segments.Length} · {text}",token);
                // Current console controller verifies ticks, not the actual observed POV.
                await cache.CommitAsync(s,pending,false,token);
            }
            finally
            {
                try{File.Delete(pending);File.Delete(pending+".partial.mp4");}catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
        DemoClipStatus.Text=$"Edit Maker : {segments.Length}/{segments.Length} séquences présentes dans le cache. POV à vérifier manuellement.";
    }
}
