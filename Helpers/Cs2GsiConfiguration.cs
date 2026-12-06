using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ClipForge.Helpers;

internal static class Cs2GsiConfiguration
{
    private const string Marker="// Managed by ESALT Clip - Game State Integration";
    internal const string FileName="gamestate_integration_esaltclip.cfg";

    internal static string? ResolveFolder(string? selected)
    {
        if(string.IsNullOrWhiteSpace(selected))return null;
        try
        {
            string root=Path.GetFullPath(selected);
            foreach(string cfg in new[]{Path.Combine(root,"game","csgo","cfg"),Path.Combine(root,"csgo","cfg"),root})
            {
                if(!Directory.Exists(cfg)||!Path.GetFileName(cfg).Equals("cfg",StringComparison.OrdinalIgnoreCase))continue;
                var parent=Directory.GetParent(cfg);
                if(parent is null||!parent.Name.Equals("csgo",StringComparison.OrdinalIgnoreCase))continue;
                var game=parent.Parent;
                if(game is not null&&File.Exists(Path.Combine(game.FullName,"bin","win64","cs2.exe")))return cfg;
            }
        }
        catch{ }
        return null;
    }

    private static string? ReadSmall(string file)
    {
        if(!File.Exists(file)||new FileInfo(file).Length>2*1024*1024)return null;
        return File.ReadAllText(file);
    }

    internal static string? Find()
    {
        var roots=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamPath",null) is string s)roots.Add(s);
            if(Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam","InstallPath",null) is string l)roots.Add(l);
        }
        catch{ }
        roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"Steam"));
        foreach(string root in roots.ToArray())
        {
            try
            {
                string? libraries=ReadSmall(Path.Combine(root,"steamapps","libraryfolders.vdf"));
                if(libraries is null)continue;
                foreach(Match m in Regex.Matches(libraries,"\"path\"\\s*\"([^\"]+)\"",RegexOptions.IgnoreCase,TimeSpan.FromSeconds(1)))
                    roots.Add(m.Groups[1].Value.Replace("\\\\","\\"));
            }
            catch{ }
        }
        foreach(string root in roots)
        {
            try
            {
                string common=Path.Combine(root,"steamapps","common");
                string? manifest=ReadSmall(Path.Combine(root,"steamapps","appmanifest_730.acf"));
                string name=manifest is null?"":Regex.Match(manifest,"\"installdir\"\\s*\"([^\"]+)\"",RegexOptions.IgnoreCase,TimeSpan.FromSeconds(1)).Groups[1].Value;
                if(name.Length>0&&name==Path.GetFileName(name)&&name!="."&&name!="..")
                {
                    var found=ResolveFolder(Path.Combine(common,name));
                    if(found is not null)return found;
                }
                var fallback=ResolveFolder(Path.Combine(common,"Counter-Strike Global Offensive"));
                if(fallback is not null)return fallback;
            }
            catch{ }
        }
        return null;
    }

    internal static void Install(string cfg,string token)
    {
        if(!Cs2MatchState.ValidToken(token))throw new InvalidOperationException("Identifiant local invalide.");
        cfg=ResolveFolder(cfg)??throw new InvalidOperationException("Dossier CS2 non reconnu.");
        string file=Path.Combine(cfg,FileName);
        if(File.Exists(file)&&!(ReadSmall(file)?.StartsWith(Marker,StringComparison.Ordinal)??false))
            throw new IOException("Un fichier GSI du même nom existe déjà. ESALT ne l’écrasera pas.");
        string content=Marker+"\n\"ESALT Clip\"\n{\n"
            +$"  \"uri\" \"http://127.0.0.1:{Cs2GsiReceiver.Port}/esalt/cs2\"\n"
            +"  \"timeout\" \"3.0\"\n  \"buffer\" \"0.5\"\n  \"throttle\" \"1.0\"\n  \"heartbeat\" \"10.0\"\n"
            +$"  \"auth\" {{ \"token\" \"{token}\" }}\n"
            +"  \"data\" { \"provider\" \"1\" \"map\" \"1\" \"player_id\" \"1\" }\n}\n";
        string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllText(temp,content,new UTF8Encoding(false));File.Move(temp,file,true);}
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
