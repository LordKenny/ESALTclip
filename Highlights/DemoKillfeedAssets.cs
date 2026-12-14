using System.IO;
using System.IO.Compression;
using System.Text.RegularExpressions;

namespace ClipForge.Highlights;

// Assets are supplied locally by the user. No Valve artwork or third-party
// font is bundled, downloaded automatically, or redistributed with ESALT.
internal static class DemoKillfeedAssets
{
    internal static string Root=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ClipForge","KillfeedAssets");
    internal static string FontPath=>Path.Combine(Root,"Stratum2-Black.otf");
    internal static void Import(string archive)
    {
        string temporary=Root+"-"+Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(temporary);
        try
        {
            using var zip=ZipFile.OpenRead(archive);
            long total=0;
            foreach(var entry in zip.Entries)
            {
                string name=entry.FullName.Replace('\\','/');
                var match=Regex.Match(name,@"(?:^|/)public/(?<file>(?:weapons|deathnotice)/[a-z0-9_]+\.svg|Stratum2-Black\.otf)$",RegexOptions.CultureInvariant);
                if(!match.Success)continue;
                if(entry.Length<=0||entry.Length>2*1024*1024||(total+=entry.Length)>16*1024*1024)
                    throw new InvalidOperationException("Ressources killfeed trop volumineuses.");
                string destination=Path.Combine(temporary,match.Groups["file"].Value.Replace('/',Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                entry.ExtractToFile(destination,false);
            }
            if(!File.Exists(Path.Combine(temporary,"Stratum2-Black.otf"))||!File.Exists(Path.Combine(temporary,"weapons","ak47.svg"))||!File.Exists(Path.Combine(temporary,"deathnotice","icon_headshot.svg")))
                throw new InvalidOperationException("ZIP incompatible : police et icônes du générateur CS2 requises.");
            string previous=Root+"-previous";
            if(Directory.Exists(previous))Directory.Delete(previous,true);
            if(Directory.Exists(Root))Directory.Move(Root,previous);
            try{Directory.Move(temporary,Root);}
            catch{if(Directory.Exists(previous)&&!Directory.Exists(Root))Directory.Move(previous,Root);throw;}
            if(Directory.Exists(previous))Directory.Delete(previous,true);
        }
        finally{if(Directory.Exists(temporary))Directory.Delete(temporary,true);}
    }
}
