using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using ClipForge.Helpers;
using Microsoft.Win32;

namespace ClipForge;

public partial class MainWindow
{
    private sealed record CompressItem(string Path,string Label);
    private CancellationTokenSource? _compressionCancellation;
    private Task<CompressionResult>? _compressionTask;
    private string? _compressedPath;
    private static string CompressorFolder=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),"ClipForge");
    private static string FormatMB(long bytes)=>$"{bytes/1000000d:0.0} Mo";

    private void CompressorNav_Click(object sender,RoutedEventArgs e)
    {
        ShowPage(CompressorPage,CompressorNav,"Compresseur","Réduis la taille de tes clips, sans modifier l’original.");
        if(_compressionCancellation is null)RefreshCompressionClips();
    }
    private void CompressRefresh_Click(object sender,RoutedEventArgs e)=>RefreshCompressionClips();
    private void RefreshCompressionClips()
    {
        if(_compressionCancellation is not null)return;
        try
        {
            string? old=(CompressClipBox.SelectedItem as CompressItem)?.Path;
            Directory.CreateDirectory(CompressorFolder);
            var items=new DirectoryInfo(CompressorFolder).EnumerateFiles("*.mp4").OrderByDescending(f=>f.LastWriteTimeUtc)
                .Select(f=>new CompressItem(f.FullName,$"{f.Name}  ·  {FormatMB(f.Length)}")).ToList();
            if(old is not null&&File.Exists(old)&&!items.Any(i=>i.Path==old))
                items.Insert(0,new CompressItem(old,Path.GetFileName(old)));
            CompressClipBox.ItemsSource=items;
            CompressClipBox.SelectedItem=items.FirstOrDefault(i=>i.Path==old)??items.FirstOrDefault();
        }
        catch(Exception ex){CompressStatus.Text=ex.Message;}
    }
    private void CompressClip_Changed(object sender,SelectionChangedEventArgs e)
    {
        if(CompressSourceInfo is null||_compressionCancellation is not null)return;
        try
        {
            var item=CompressClipBox.SelectedItem as CompressItem;
            CompressSourceInfo.Text=item is null?"Choisis un clip.":Path.GetFileName(item.Path);
            CompressBeforeText.Text=item is null?"—":FormatMB(new FileInfo(item.Path).Length);
            CompressAfterText.Text="—";CompressSavingsText.Text="En attente d’un encodage";CompressProgress.Value=0;
            _compressedPath=null;CompressOpenButton.IsEnabled=false;
        }
        catch(Exception ex){CompressStatus.Text=ex.Message;}
    }
    private void CompressBrowse_Click(object sender,RoutedEventArgs e)
    {
        if(_compressionCancellation is not null)return;
        var dialog=new OpenFileDialog{Filter="Vidéos|*.mp4;*.mkv;*.mov;*.webm;*.avi|Tous les fichiers|*.*",CheckFileExists=true};
        if(dialog.ShowDialog(this)!=true)return;
        var items=CompressClipBox.Items.OfType<CompressItem>().ToList();
        var item=items.FirstOrDefault(i=>i.Path==dialog.FileName)??new CompressItem(dialog.FileName,Path.GetFileName(dialog.FileName));
        if(!items.Contains(item))items.Insert(0,item);
        CompressClipBox.ItemsSource=items;CompressClipBox.SelectedItem=item;
    }
    private static string SelectedTag(ComboBox box,string fallback)=>(box.SelectedItem as ComboBoxItem)?.Tag as string??fallback;
    private void SetCompressionBusy(bool busy)
    {
        CompressClipBox.IsEnabled=CompressBrowseButton.IsEnabled=CompressRefreshButton.IsEnabled=CompressModeBox.IsEnabled=CompressResolutionBox.IsEnabled=CompressFpsBox.IsEnabled=CompressStartButton.IsEnabled=!busy;
        CompressCancelButton.IsEnabled=busy;
        CompressOpenButton.IsEnabled=!busy&&_compressedPath is not null;
    }
    private async void CompressStart_Click(object sender,RoutedEventArgs e)
    {
        if(_compressionCancellation is not null||_shutdownInProgress||_closeRequested)return;
        if(CompressClipBox.SelectedItem is not CompressItem item){CompressStatus.Text="Choisis un clip.";return;}
        if(_recording||_busy||_savingClip||_replayBusy||_audioTesting||(_audioStudioView?.IsExportingForCompression??false))
        {CompressStatus.Text="Attends la fin de l’enregistrement ou de l’export en cours.";return;}
        var dialog=new SaveFileDialog{Filter="Vidéo MP4|*.mp4",DefaultExt=".mp4",AddExtension=true,OverwritePrompt=false,
            InitialDirectory=CompressorFolder,FileName=Path.GetFileNameWithoutExtension(item.Path)+"_compresse.mp4"};
        if(dialog.ShowDialog(this)!=true)return;
        if(File.Exists(dialog.FileName)){CompressStatus.Text="Ce nom existe déjà. Choisis un nouveau fichier.";return;}
        string destination=dialog.FileName;
        var options=new CompressionOptions(SelectedTag(CompressModeBox,"balanced"),int.Parse(SelectedTag(CompressResolutionBox,"0")),int.Parse(SelectedTag(CompressFpsBox,"0")));
        using var cancel=new CancellationTokenSource();
        _compressionCancellation=cancel;_compressedPath=null;
        SetCompressionBusy(true);CompressProgress.Value=0;CompressAfterText.Text="—";CompressSavingsText.Text="Encodage en cours…";
        CompressStatus.Text="Compression en cours…";
        double last=-1;
        var progress=new Progress<double>(p=>{if(ReferenceEquals(_compressionCancellation,cancel)&&p>=last+1){last=p;CompressProgress.Value=p;CompressStatus.Text=$"Compression · {p:0} %";}});
        try
        {
            _compressionTask=Task.Run(()=>ClipCompressor.CompressAsync(FFmpegLocator.Find("ffmpeg.exe"),FFmpegLocator.Find("ffprobe.exe"),item.Path,destination,options,progress,cancel.Token));
            var result=await _compressionTask;
            _compressedPath=result.Path;
            CompressBeforeText.Text=FormatMB(result.Before);CompressAfterText.Text=FormatMB(result.After);
            double savings=100*(1-result.After/(double)Math.Max(1,result.Before));
            CompressSavingsText.Text=savings>=0?$"{savings:0.0} % d’espace économisé":$"Le résultat est {Math.Abs(savings):0.0} % plus volumineux.";
            CompressProgress.Value=100;CompressStatus.Text="Terminé · "+Path.GetFileName(result.Path);
            RefreshDashboard();_audioStudioView?.RefreshAfterCapture();
        }
        catch(OperationCanceledException){CompressStatus.Text="Compression annulée. Original conservé.";CompressProgress.Value=0;}
        catch(Exception ex){CompressStatus.Text="Compression impossible : "+ex.Message;}
        finally{_compressionTask=null;_compressionCancellation=null;SetCompressionBusy(false);}
    }
    private void CompressCancel_Click(object sender,RoutedEventArgs e)
    {
        _compressionCancellation?.Cancel();CompressCancelButton.IsEnabled=false;
    }
    private void CompressOpen_Click(object sender,RoutedEventArgs e)
    {
        try{if(_compressedPath is not null&&File.Exists(_compressedPath))Process.Start(new ProcessStartInfo(Path.GetDirectoryName(_compressedPath)!){UseShellExecute=true});}
        catch(Exception ex){CompressStatus.Text=ex.Message;}
    }
    private async Task StopCompressionForShutdownAsync()
    {
        _compressionCancellation?.Cancel();
        if(_compressionTask is not null)try{await _compressionTask;}catch{}
    }
}
