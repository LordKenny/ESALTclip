namespace ClipForge.Helpers;

internal static class GameDetectionRules
{
    // Exclusions are ordinary desktop tools, not an allowlist of games.
    private static readonly HashSet<string> Ignore = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer","dwm","taskmgr","searchhost","startmenuexperiencehost","shellexperiencehost","applicationframehost",
        "esaltclip","clipforge","discord","discordcanary","discordptb","spotify","steam","steamwebhelper",
        "epicgameslauncher","eadesktop","ubisoftconnect","upc","battle.net","battlenet","riotclientservices","riotclientux",
        "goggalaxy","galaxyclient","xbox","gamingservices","chrome","msedge","firefox","brave","opera","opera_gx","vivaldi",
        "obs64","obs32","code","devenv","notepad","notepad++","windowsterminal","powershell","pwsh","cmd","systemsettings",
        "snippingtool","winword","excel","powerpnt","teams","ms-teams","slack","vlc","mpc-hc64","calculatorapp"
    };

    internal static bool IsIgnored(string process,string path)
    {
        var p=path.Replace('\\','/').ToLowerInvariant();
        return Ignore.Contains(process)||p.Contains("/windows/system32/")||p.Contains("/windows/syswow64/")
            ||p.Contains("/windows/immersivecontrolpanel/")||p.Contains("/windows/systemapps/");
    }

    internal static bool LooksLikeGame(string path,bool coversMonitor,string description)
    {
        var p=path.Replace('\\','/').ToLowerInvariant();
        return coversMonitor || p.Contains("/steamapps/common/") || p.Contains("/gog games/")
            ||p.Contains("/epic games/") || p.Contains("/riot games/") || p.Contains("/xboxgames/")
            ||p.Contains("/games/") || p.Contains("/jeux/") || p.Contains("/binaries/win64/")
            ||description.Contains("video game",StringComparison.OrdinalIgnoreCase);
    }

    // Display aliases are cosmetic only. Unknown games still use metadata;
    // process identification and audio routing do not depend on these names.
    internal static string DisplayName(string exe,string product,string description)
    {
        if(string.Equals(exe,"cs2",StringComparison.OrdinalIgnoreCase))
            return "Counter-Strike 2";

        bool Useful(string value) => !string.IsNullOrWhiteSpace(value)
            && !string.Equals(value.Trim(),exe,StringComparison.OrdinalIgnoreCase)
            && !string.Equals(value.Trim(),exe+".exe",StringComparison.OrdinalIgnoreCase);
        return Useful(product)?product.Trim():Useful(description)?description.Trim():exe;
    }

    internal static string[] TrackNames(bool auto,IEnumerable<string> selected) =>
        (auto ? new[]{"Jeu (auto)"}.Concat(selected.Take(2)) : selected.Take(3)).ToArray();

    internal static string FilePrefix(string? name)
    {
        if(string.IsNullOrWhiteSpace(name))return "";
        var clean=new string(name.Trim().Select(c=>char.IsControl(c)||"<>:\"/\\|?*".Contains(c)?'_':c).Take(64).ToArray()).Trim(' ','.','_');
        return clean.Length==0?"":clean+"_";
    }
}
