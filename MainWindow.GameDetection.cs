using System.Diagnostics;
using System.Windows;
using ClipForge.Audio;
using ClipForge.Helpers;

namespace ClipForge;

public partial class MainWindow
{
    private DetectedGame? _detectedGame;
    private IntPtr _lastGameWindow;
    private int _lastGamePid;
    private bool _gameProbeBusy;
    private int _gameEpoch;
    private DateTime _nextGameProbe;
    private bool _manualGame;

    private void PublishDetectedGame(DetectedGame? game)
    {
        _detectedGame=game;
        _replay.SetAutomaticGame(game?.Pid??0);
        string label=!_settings.AutoDetectGame?"Détection désactivée":
            game is null?"Aucun jeu détecté":game.Name+(game.Manual?" · manuel":game.LikelyGame?" · détecté":" · application candidate");
        if(HomeDetectedGame.Text!=label)HomeDetectedGame.Text=label;
        if(DetectedGameStatus.Text!=label)DetectedGameStatus.Text=label;
        RefreshDiscordPresence();
    }

    private void ResetGameDetection()
    {
        _gameEpoch++;
        _manualGame=false;
        _lastGameWindow=IntPtr.Zero;
        _lastGamePid=0;
        _nextGameProbe=DateTime.MinValue;
        PublishDetectedGame(null);
    }

    private async void TickGameDetection()
    {
        if(!_settings.AutoDetectGame||_shutdownInProgress||_closeRequested||_gameProbeBusy)return;
        _gameProbeBusy=true;
        int epoch=_gameEpoch;
        try
        {
            IntPtr hwnd=_replay.IsRunning && _replay.ActiveCaptureWindow!=IntPtr.Zero
                ? _replay.ActiveCaptureWindow : GetForegroundWindow();
            int pid=GameDetector.WindowPid(hwnd);
            bool same=hwnd==_lastGameWindow&&pid==_lastGamePid;
            bool alive=_detectedGame is not null&&GameDetector.IsAlive(_detectedGame.Pid);
            if(!alive&&_detectedGame is not null)
            {
                _manualGame=false;
                PublishDetectedGame(null);
                same=false;
            }
            if(_manualGame&&alive)return;
            if(same&&DateTime.UtcNow<_nextGameProbe)return;
            _lastGameWindow=hwnd;_lastGamePid=pid;
            // A stable foreground window needs no metadata read every second.
            _nextGameProbe=DateTime.UtcNow.AddSeconds(12);
            if(pid<=0||pid==Environment.ProcessId)return;
            var candidate=await Task.Run(()=>GameDetector.Inspect(hwnd));
            if(epoch!=_gameEpoch||_shutdownInProgress||_closeRequested||!_settings.AutoDetectGame||_manualGame)return;
            IntPtr activeWindow=_replay.IsRunning && _replay.ActiveCaptureWindow!=IntPtr.Zero
                ? _replay.ActiveCaptureWindow : GetForegroundWindow();
            if(candidate is null||candidate.Pid!=pid||activeWindow!=hwnd)return;
            // Alt-tab into a desktop application must not replace a detected game.
            if(_detectedGame is {LikelyGame:true} && !candidate.LikelyGame && alive)return;
            if(_detectedGame!=candidate)PublishDetectedGame(candidate);
        }
        catch(Exception ex){Debug.WriteLine(ex);}
        finally{_gameProbeBusy=false;}
    }

    private void UseSelectedGame_Click(object sender,RoutedEventArgs e)
    {
        if(!_settings.AutoDetectGame){DetectedGameStatus.Text="Active et enregistre la détection automatique d’abord.";return;}
        if(ApplicationAudioComboBox.SelectedItem is not ApplicationAudioSource app){DetectedGameStatus.Text="Choisis une application dans la liste.";return;}
        var game=GameDetector.InspectProcess(app.ProcessId,false,true);
        if(game is null){DetectedGameStatus.Text="Application indisponible.";return;}
        _gameEpoch++;_manualGame=true;PublishDetectedGame(game);
    }

    private void ResumeGameDetection_Click(object sender,RoutedEventArgs e)
    {
        ResetGameDetection();
        TickGameDetection();
    }
}
