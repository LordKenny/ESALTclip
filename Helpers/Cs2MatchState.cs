using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ClipForge.Helpers;

internal static class Cs2MatchState
{
    internal static bool ValidToken(string? token) => token is {Length:64} && token.All(Uri.IsHexDigit);

    private static JsonElement Get(JsonElement node,string key) =>
        node.ValueKind==JsonValueKind.Object&&node.TryGetProperty(key,out var value)?value:default;
    private static string Str(JsonElement node,string key) =>
        Get(node,key) is {ValueKind:JsonValueKind.String} value ? value.GetString()??"" : "";
    private static int? Number(JsonElement node,string key)
    {
        var value=Get(node,key);
        return value.ValueKind==JsonValueKind.Number&&value.TryGetInt32(out int n)&&n>=0&&n<=9999?n:null;
    }

    // True = authenticated valid GSI message (including main menu). A null
    // summary clears the previous match; invalid data does not alter it.
    internal static bool TryParse(ReadOnlyMemory<byte> data,string token,out string? summary)
    {
        summary=null;
        if(!ValidToken(token))return false;
        try
        {
            using var doc=JsonDocument.Parse(data,new JsonDocumentOptions{MaxDepth=32});
            var root=doc.RootElement;
            string received=Str(Get(root,"auth"),"token");
            if(received.Length!=token.Length||!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(received),Encoding.UTF8.GetBytes(token)))return false;
            var provider=Get(root,"provider");
            if(Number(provider,"appid")!=730)return false;
            var map=Get(root,"map");
            string raw=Str(map,"name"),phase=Str(map,"phase"),mode=Str(map,"mode");
            if(string.IsNullOrWhiteSpace(raw))return true;
            if(phase is not ("live" or "warmup" or "intermission" or "gameover"))return true;
            var label=mode switch
            {
                "competitive"=>"Compétitif / Premier",
                "premier"=>"Premier",
                "scrimcomp2v2" or "wingman"=>"Wingman",
                "casual"=>"Occasionnel",
                "deathmatch"=>"Match à mort",
                "gungameprogressive"=>"Course à l’armement",
                "retakes"=>"Retakes",
                "training"=>"Entraînement",
                "custom"=>"Partie personnalisée",
                _=>"En match"
            };
            string clean=raw.Split('/','\\').LastOrDefault()??"";
            if(clean.StartsWith("de_",StringComparison.OrdinalIgnoreCase)||clean.StartsWith("cs_",StringComparison.OrdinalIgnoreCase)||clean.StartsWith("ar_",StringComparison.OrdinalIgnoreCase))clean=clean[3..];
            clean=new string(clean.Where(c=>char.IsLetterOrDigit(c)||c=='_'||c=='-'||c==' ').Take(35).ToArray()).Replace('_',' ');
            string name=CultureInfo.InvariantCulture.TextInfo.ToTitleCase(clean);
            if(name.Length==0)name="Carte inconnue";
            string text=label+" · "+name;
            if(phase=="warmup"){summary=text+" · Échauffement";return true;}
            // Team ordering is player-relative only for our own identity.
            // When observing another player, report explicitly labelled sides.
            int? ct=Number(Get(map,"team_ct"),"score"),t=Number(Get(map,"team_t"),"score");
            var player=Get(root,"player");
            string owner=Str(provider,"steamid"),observed=Str(player,"steamid");
            string side=owner.Length>0&&owner==observed?Str(player,"team"):"";
            if(ct.HasValue&&t.HasValue&&mode is "competitive" or "premier" or "scrimcomp2v2" or "wingman" or "casual" or "custom")
            {
                string score=side=="CT"?$"{ct} - {t}":side=="T"?$"{t} - {ct}":$"CT {ct} - {t} T";
                text+=" ("+score+")";
                if(phase=="gameover")
                {
                    if(side=="CT"||side=="T")
                    {
                        int ours=side=="CT"?ct.Value:t.Value,theirs=side=="CT"?t.Value:ct.Value;
                        text+=" · "+(ours>theirs?"Victoire":ours<theirs?"Défaite":"Égalité");
                    }
                    else text+=" · Terminé";
                }
            }
            else if(phase=="gameover")text+=" · Terminé";
            summary=text;
            return true;
        }
        catch(JsonException){return false;}
    }
}
