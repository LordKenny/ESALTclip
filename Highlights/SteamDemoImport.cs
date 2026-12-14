using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace ClipForge.Highlights;

internal static class SteamDemoImport
{
    internal static bool ValidCode(string code)=>Regex.IsMatch(code,@"\ACSGO-(?:[ABCDEFGHJKLMNOPQRSTUVWXYZabcdefhijkmnopqrstuvwxyz23456789]{5}-){4}[ABCDEFGHJKLMNOPQRSTUVWXYZabcdefhijkmnopqrstuvwxyz23456789]{5}\z",RegexOptions.CultureInvariant);

    private static Dictionary<string,(long Length,DateTime Write)> Scan(string folder)
    {
        var result=new Dictionary<string,(long,DateTime)>(StringComparer.OrdinalIgnoreCase);
        if(!Directory.Exists(folder))return result;
        foreach(string path in Directory.EnumerateFiles(folder,"*.dem",SearchOption.TopDirectoryOnly))
        {
            try{var f=new FileInfo(path);if(f.Exists)result[path]=(f.Length,f.LastWriteTimeUtc);}
            catch(IOException){}
        }
        return result;
    }

    internal static async Task<string> FetchAsync(string code,Action<string> progress,CancellationToken token)
    {
        if(!ValidCode(code))throw new ArgumentException("Code de partage invalide.");
        if(Cs2DemoSession.IsGameRunning())throw new InvalidOperationException("Ferme CS2 avant l’import.");
        var steam=Cs2DemoSession.Steam();
        string folder=Path.Combine(Cs2DemoSession.GameFolder(steam.Root),"csgo","replays");
        var before=Scan(folder);
        token.ThrowIfCancellationRequested();
        var psi=new ProcessStartInfo(Path.Combine(steam.Root,"steam.exe")){UseShellExecute=false};
        foreach(string arg in new[]{"-applaunch","730","+csgo_download_match",code})psi.ArgumentList.Add(arg);
        using(var launch=Process.Start(psi)??throw new InvalidOperationException("Impossible de lancer Steam.")){}
        progress("Steam / CS2 : téléchargement demandé… Ne télécharge pas d’autre démo pendant cet import.");
        var timer=Stopwatch.StartNew();
        string? candidate=null;
        (long Length,DateTime Write) last=default;
        TimeSpan stable=TimeSpan.Zero;
        bool observedGame=false;
        while(timer.Elapsed<TimeSpan.FromMinutes(8))
        {
            await Task.Delay(1000,token);
            bool running=Cs2DemoSession.IsGameRunning();
            if(running)observedGame=true;
            var changed=Scan(folder).Where(p=>!before.TryGetValue(p.Key,out var old)||old!=p.Value).ToArray();
            if(changed.Length>1)throw new InvalidOperationException("Plusieurs démos ont changé. Importe le bon fichier manuellement.");
            if(changed.Length==1)
            {
                var item=changed[0];
                if(candidate!=item.Key||last!=item.Value){candidate=item.Key;last=item.Value;stable=timer.Elapsed;}
                else if(timer.Elapsed-stable>=TimeSpan.FromSeconds(8)&&last.Length>8)
                {
                    if(last.Length>4L*1024*1024*1024)throw new InvalidOperationException("Démo trop volumineuse (4 Gio).");
                    try
                    {
                        using var stream=new FileStream(candidate,FileMode.Open,FileAccess.Read,FileShare.Read);
                        byte[] header=new byte[8];
                        stream.ReadExactly(header);
                        if(System.Text.Encoding.ASCII.GetString(header)!="PBDEMS2\0")throw new InvalidOperationException("Le fichier reçu n’est pas une démo CS2 valide.");
                        return candidate;
                    }
                    catch(IOException){}
                }
                progress($"Steam / CS2 : {item.Value.Length/1048576.0:F1} Mio reçus · vérification du fichier…");
            }
            else {candidate=null;stable=timer.Elapsed;}
            if(observedGame&&!running&&changed.Length==0)throw new InvalidOperationException("CS2 a été fermé sans télécharger de démo.");
        }
        throw new TimeoutException("Aucune démo complète détectée. Code expiré, téléchargement indisponible ou CS2 n’a pas traité la commande. Vérifie le jeu.");
    }
}
