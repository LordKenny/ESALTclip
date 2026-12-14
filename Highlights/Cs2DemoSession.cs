using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ClipForge.Highlights;

// Temporary local video profile only. Never change Steam launch options,
// inject into the game, edit autoexec, or close a pre-existing game.
internal static class Cs2DemoSession
{
    private static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ClipForge","Cs2DemoSession");
    private static readonly string Journal=Path.Combine(Root,"pending.json");
    private static readonly string Backup=Path.Combine(Root,"video.original");
    private static readonly Regex LibraryPath=new(@"""path""\s+""([^""]+)""",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
    private sealed record ConfigBackup(string Name,string Bytes);
    private sealed record Pending(string VideoPath,string StagedDemo,string SteamRoot,uint Account)
    {
        public ConfigBackup[]? ExtraConfigs { get; init; }
        public string? ControlCfg { get; init; }
    }
    private static bool IsExtraConfig(string name)=>Regex.IsMatch(name,@"^cs2_user_(?:keys|convars)[a-zA-Z0-9_]*\.vcfg$");
    private static ConfigBackup[] SnapshotConfigs(string folder)
    {
        return Directory.EnumerateFiles(folder).Where(p=>IsExtraConfig(Path.GetFileName(p))).Select(p=>
        {
            if(new FileInfo(p).Length>1024*1024)throw new InvalidOperationException("Configuration CS2 trop volumineuse.");
            return new ConfigBackup(Path.GetFileName(p),Convert.ToBase64String(File.ReadAllBytes(p)));
        }).ToArray();
    }
    private static void RestoreConfigs(string folder,ConfigBackup[] backups)
    {
        var names=new HashSet<string>(backups.Select(b=>b.Name),StringComparer.OrdinalIgnoreCase);
        foreach(var b in backups)
        {
            if(!IsExtraConfig(b.Name))throw new InvalidOperationException("Nom de configuration invalide.");
            AtomicWrite(Path.Combine(folder,b.Name),Convert.FromBase64String(b.Bytes));
        }
        foreach(var p in Directory.EnumerateFiles(folder).Where(p=>IsExtraConfig(Path.GetFileName(p))&&!names.Contains(Path.GetFileName(p))))File.Delete(p);
    }
    internal static (string Cfg,string Log) ControlPaths()
    {
        var p=JsonSerializer.Deserialize<Pending>(File.ReadAllText(Journal))??throw new InvalidOperationException("Session de démo absente.");
        if(p.ControlCfg is null)throw new InvalidOperationException("Relance la démo avec le nouveau profil.");
        string game=GameFolder(p.SteamRoot);
        if(!Regex.IsMatch(Path.GetFileName(p.ControlCfg),@"^esalt_demo_[a-f0-9]{32}\.cfg$")||
          !string.Equals(Path.GetDirectoryName(p.ControlCfg),Path.Combine(game,"csgo","cfg"),StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Fichier de pilotage invalide.");
        return(p.ControlCfg,Path.Combine(game,"csgo","console.log"));
    }
    internal static bool HasPending=>File.Exists(Journal);
    internal static bool IsGameRunning()
    {
        var list=Process.GetProcessesByName("cs2");
        try{return list.Length>0;}finally{foreach(var p in list)p.Dispose();}
    }

    internal static (string Root,uint Account) Steam()
    {
        string? path=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamPath",null) as string;
        if(string.IsNullOrWhiteSpace(path))path=Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam","InstallPath",null) as string;
        if(string.IsNullOrWhiteSpace(path)||!File.Exists(Path.Combine(path,"steam.exe")))throw new InvalidOperationException("Steam introuvable.");
        var value=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam\ActiveProcess","ActiveUser",null);
        uint account=value is int n?unchecked((uint)n):0;
        if(account==0)throw new InvalidOperationException("Connecte-toi à Steam avant de lancer une démo.");
        return(Path.GetFullPath(path),account);
    }
    internal static string GameFolder(string steam)
    {
        var libraries=new List<string>{steam};
        string file=Path.Combine(steam,"steamapps","libraryfolders.vdf");
        if(File.Exists(file)&&new FileInfo(file).Length<=2*1024*1024)
            foreach(Match m in LibraryPath.Matches(File.ReadAllText(file)))
                libraries.Add(m.Groups[1].Value.Replace(@"\\",@"\"));
        foreach(var library in libraries.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if(!Path.IsPathFullyQualified(library))continue;
            string apps=Path.Combine(library,"steamapps");
            if(!File.Exists(Path.Combine(apps,"appmanifest_730.acf")))continue;
            string root=Path.Combine(apps,"common","Counter-Strike Global Offensive","game");
            if(File.Exists(Path.Combine(root,"bin","win64","cs2.exe"))&&Directory.Exists(Path.Combine(root,"csgo")))return root;
        }
        throw new InvalidOperationException("Installation CS2 introuvable dans les bibliothèques Steam.");
    }
    private static string VideoPath(string root,uint account)=>Path.Combine(root,"userdata",account.ToString(System.Globalization.CultureInfo.InvariantCulture),"730","local","cfg","cs2_video.txt");
    private static void AtomicWrite(string path,byte[] bytes)
    {
        string temp=path+".esalt-"+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllBytes(temp,bytes);File.Move(temp,path,true);}
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
    private static string Set(string text,string key,int value,bool required)
    {
        var pattern=new Regex("(?m)^([ \\t]*\""+Regex.Escape(key)+"\"[ \\t]+)\"[^\"\\r\\n]*\"",
            RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(250));
        if(pattern.IsMatch(text))return pattern.Replace(text,m=>m.Groups[1].Value+"\""+value+"\"",1);
        if(required)throw new InvalidOperationException("Profil vidéo CS2 non reconnu : "+key);
        return text;
    }
    internal static string RenderProfile(string original,int width,int height)
    {
        string text=Set(original,"setting.defaultres",width,true);
        text=Set(text,"setting.defaultresheight",height,true);
        text=Set(text,"setting.fullscreen",0,true);
        text=Set(text,"setting.coop_fullscreen",0,false);
        text=Set(text,"setting.nowindowborder",1,false);
        text=Set(text,"setting.aspectratiomode",1,false);
        text=Set(text,"setting.mat_vsync",0,false);
        return text;
    }
    internal static void Restore()
    {
        if(!HasPending)return;
        if(IsGameRunning())throw new InvalidOperationException("Ferme CS2 avant de restaurer le profil original.");
        var p=JsonSerializer.Deserialize<Pending>(File.ReadAllText(Journal))??throw new InvalidOperationException("Journal de restauration illisible.");
        // Only restore the exact recognized video config and delete our own staged file.
        var (steam,account)=Steam();
        if(!string.Equals(steam,p.SteamRoot,StringComparison.OrdinalIgnoreCase)||account!=p.Account||
           !string.Equals(VideoPath(steam,account),p.VideoPath,StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Reconnecte le compte Steam utilisé pour cette session afin de restaurer son profil.");
        if(!File.Exists(Backup))throw new InvalidOperationException("Sauvegarde originale introuvable : "+Backup);
        AtomicWrite(p.VideoPath,File.ReadAllBytes(Backup));
        if(Path.GetFileName(p.StagedDemo).StartsWith("esalt_demo_",StringComparison.Ordinal)&&
           Regex.IsMatch(Path.GetFileName(p.StagedDemo),@"^esalt_demo_[a-f0-9]{32}\.dem$")&&
           string.Equals(Path.GetDirectoryName(p.StagedDemo),Path.Combine(GameFolder(steam),"csgo"),StringComparison.OrdinalIgnoreCase))
            File.Delete(p.StagedDemo);
        if(p.ExtraConfigs is not null)RestoreConfigs(Path.GetDirectoryName(p.VideoPath)!,p.ExtraConfigs);
        string csgo=Path.Combine(GameFolder(steam),"csgo");
        if(p.ControlCfg is not null&&Regex.IsMatch(Path.GetFileName(p.ControlCfg),@"^esalt_demo_[a-f0-9]{32}\.cfg$")&&
            string.Equals(Path.GetDirectoryName(p.ControlCfg),Path.Combine(csgo,"cfg"),StringComparison.OrdinalIgnoreCase))File.Delete(p.ControlCfg);
        File.Delete(Journal);File.Delete(Backup);
    }
    internal static async Task RunAsync(string input,int width,int height,Action<string> status,CancellationToken token)
    {
        if(IsGameRunning())throw new InvalidOperationException("Ferme CS2 avant de lancer le profil Highlights.");
        if(HasPending)Restore();
        if((width,height) is not ((1280,720) or (1920,1080) or (2560,1440)))throw new ArgumentException("Résolution de rendu invalide.");
        var (steam,account)=Steam();string game=GameFolder(steam);
        string video=VideoPath(steam,account);
        if(!File.Exists(video)||new FileInfo(video).Length>256*1024)throw new InvalidOperationException("Profil vidéo CS2 absent ou invalide. Lance le jeu normalement une fois puis ferme-le.");
        byte[] original=File.ReadAllBytes(video);
        string text=File.ReadAllText(video);
        string profile=RenderProfile(text,width,height);
        string name="esalt_demo_"+Guid.NewGuid().ToString("N");
        string staged=Path.Combine(game,"csgo",name+".dem");
        Directory.CreateDirectory(Root);
        // Persist original bytes and journal before any change, including the demo copy.
        AtomicWrite(Backup,original);
        string cfg=Path.Combine(game,"csgo","cfg",name+".cfg");
        var extra=SnapshotConfigs(Path.GetDirectoryName(video)!);
        AtomicWrite(Journal,JsonSerializer.SerializeToUtf8Bytes(new Pending(video,staged,steam,account){ExtraConfigs=extra,ControlCfg=cfg}));
        bool requestedLaunch=false;
        try
        {
            status("Préparation d'une copie temporaire de la démo…");
            await using(var source=File.OpenRead(input))
            await using(var dest=new FileStream(staged,FileMode.CreateNew,FileAccess.Write,FileShare.None,128*1024,true))
                await source.CopyToAsync(dest,token);
            token.ThrowIfCancellationRequested();
            if(IsGameRunning())throw new InvalidOperationException("CS2 a été lancé pendant la préparation. Ferme-le puis restaure le profil.");
            AtomicWrite(video,new UTF8Encoding(false).GetBytes(profile));
            File.WriteAllText(cfg,"bind F9 \"exec "+name+"\"\ndemo_ui_mode 0\ndemo_quitafterplayback 0\ncl_drawhud_force_deathnotices 1\n",new UTF8Encoding(false));
            var psi=new ProcessStartInfo(Path.Combine(steam,"steam.exe")){UseShellExecute=false};
            foreach(string arg in new[]{"-applaunch","730","-insecure","-sw","-noborder","-w",width.ToString(),"-h",height.ToString(),"-console","-condebug","+exec",name,"+playdemo",name})
                psi.ArgumentList.Add(arg);
            token.ThrowIfCancellationRequested();
            using var launch=Process.Start(psi)??throw new InvalidOperationException("Steam n'a pas démarré.");
            requestedLaunch=true;
            status("Lancement CS2 en -insecure. Vérifie le 16:9 dans le jeu.");
            var deadline=Stopwatch.StartNew();
            while(!IsGameRunning())
            {
                if(token.IsCancellationRequested)throw new OperationCanceledException(token);
                if(deadline.Elapsed>TimeSpan.FromSeconds(90))throw new TimeoutException("CS2 n'a pas démarré. Vérifie Steam puis restaure le profil.");
                await Task.Delay(500,token);
            }
            status("CS2 ouvert : "+width+" × "+height+" demandés. Ferme CS2 pour retrouver tes réglages.");
            // Do not kill CS2 on cancellation; restoration must never race a running game.
            while(IsGameRunning())await Task.Delay(750,token);
            Restore();
            status("Session terminée : réglages vidéo originaux restaurés.");
        }
        finally
        {
            if(HasPending&&!requestedLaunch&&!IsGameRunning())Restore();
            // If Steam might still launch asynchronously or CS2 is still alive,
            // keep the journal. Manual restore or next app start can recover it.
        }
    }
}
