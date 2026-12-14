using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Wpf;
using ClipForge.Helpers;

namespace ClipForge.Highlights;

internal sealed record KillfeedRow(string Png,double Start);

// Local adaptation of ChetdeJong/cs2-killfeed-generator (MIT).
// Layout and colors follow deathnotice.tsx and consts.ts; see THIRD-PARTY-NOTICES.
internal static class DemoKillfeedRenderer
{
    private static readonly Dictionary<string,string> Aliases=new(StringComparer.OrdinalIgnoreCase)
    {
        ["Glock-18"]="glock",["Desert Eagle"]="deagle",["Dual Berettas"]="elite",["P2000"]="hkp2000",
        ["M4A4"]="m4a1",["M4A1"]="m4a1_silencer",["M4A1-S"]="m4a1_silencer",["USP-S"]="usp_silencer",
        ["PP-Bizon"]="bizon",["Galil AR"]="galilar",["SG 553"]="sg556",["R8 Revolver"]="revolver",
        ["Zeus x27"]="taser",["HE Grenade"]="hegrenade",["Incendiary Grenade"]="incgrenade",
        ["Fire"]="inferno",["Knife"]="knife",["CZ75-Auto"]="cz75a"
    };
    private static string WeaponKey(DemoKillNotice n)
    {
        if(string.Equals(n.Weapon,"Knife",StringComparison.OrdinalIgnoreCase))
            return n.AttackerSide=="T"?"knife_t":"knife";
        if(Aliases.TryGetValue(n.Weapon??"",out string? key))return key;
        return new string((n.Weapon??"").Where(char.IsAsciiLetterOrDigit).ToArray()).ToLowerInvariant();
    }
    private static string Asset(string folder,string key)
    {
        if(string.IsNullOrEmpty(key)||key.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c!='_'))
            throw new InvalidOperationException("Icône non reconnue.");
        string path=Path.Combine(DemoKillfeedAssets.Root,folder,key+".svg");
        if(!File.Exists(path))throw new InvalidOperationException("Icône manquante : "+key);
        return "data:image/svg+xml;base64,"+Convert.ToBase64String(File.ReadAllBytes(path));
    }
    private static string Icon(string folder,string key,string extra="")=>
        "<img class='"+extra+"' src='"+Asset(folder,key)+"'>";
    private static string Label(string? name,string side)=>
        "<span class='name "+(side=="CT"?"ct":side=="T"?"t":"neutral")+"'>"+WebUtility.HtmlEncode(name??"")+"</span>";
    private static string Html(DemoKillNotice n,string font)
    {
        var items=new List<string>();
        if(n.Blind)items.Add(Icon("deathnotice","blind_kill"));
        items.Add(Label(n.Attacker,n.AttackerSide));
        if(!string.IsNullOrWhiteSpace(n.Assister))
        {
            items.Add("<span class='plus'>+</span>");
            if(n.FlashAssist)items.Add(Icon("weapons","flashbang_assist"));
            items.Add(Label(n.Assister,n.AssisterSide));
        }
        items.Add(Icon("weapons",WeaponKey(n)));
        if(n.NoScope)items.Add(Icon("deathnotice","noscope"));
        if(n.Smoke)items.Add(Icon("deathnotice","smoke_kill"));
        if(n.Penetrate)items.Add(Icon("deathnotice","penetrate"));
        if(n.Headshot)items.Add(Icon("deathnotice","icon_headshot","hs"));
        items.Add(Label(n.Victim,n.VictimSide));
        return "<!doctype html><meta charset='utf-8'><style>"+
            "@font-face{font-family:Stratum;src:url(data:font/otf;base64,"+font+") format('opentype');font-display:block}"+
            "*{box-sizing:border-box}html,body{margin:0;width:1920px;height:44px;background:transparent;overflow:hidden}"+
            ".notice{position:absolute;right:22px;top:3px;display:flex;align-items:center;width:max-content;max-width:1800px;border:3px solid #e10000;border-radius:4px;background:rgba(0,0,0,.9);padding:6px 10px 3px;color:white}"+
            ".name{font:17px/24px Stratum,sans-serif;max-width:160px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;margin:0 2px 2px;text-shadow:1px 1px 0 #000}"+
            ".ct{color:#6f9ce6}.t{color:#eabe54}.neutral,.plus{color:#ddd}.plus{font:17px sans-serif;margin:0 2px}"+
            "img{height:24px;width:auto;object-fit:contain;margin:-2px 2px 0}.hs{margin-top:-4px}"+
            "</style><div class='notice'>"+string.Concat(items)+"</div>";
    }

    private static void ValidatePng(string path)
    {
        using var stream=File.OpenRead(path);
        var decoder=BitmapDecoder.Create(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
        var bitmap=new FormatConvertedBitmap(decoder.Frames[0],PixelFormats.Bgra32,null,0);
        if(bitmap.PixelWidth!=1920||bitmap.PixelHeight!=44)throw new InvalidOperationException("Taille du killfeed invalide.");
        byte[] pixels=new byte[1920*44*4];bitmap.CopyPixels(pixels,1920*4,0);
        int transparent=0,red=0;
        for(int i=0;i<pixels.Length;i+=4)
        {
            if(pixels[i+3]==0)transparent++;
            if(pixels[i+3]>200&&pixels[i+2]>150&&pixels[i+1]<60&&pixels[i]<60)red++;
        }
        if(transparent<1000||red<100)throw new InvalidOperationException("Le killfeed transparent n'a pas été rendu correctement.");
    }

    internal static async Task<IReadOnlyList<KillfeedRow>> PrepareAsync(DemoAction action,DemoSegment[] segments,string work,CancellationToken token)
    {
        if(!File.Exists(DemoKillfeedAssets.FontPath))throw new InvalidOperationException("Importe les ressources ZIP du killfeed.");
        if(action.KillNotices is null||action.KillNotices.Length!=action.Kills||
           !action.KillNotices.Select(n=>n.Tick).OrderBy(t=>t).SequenceEqual(action.KillTicks.OrderBy(t=>t)))
            throw new InvalidOperationException("Réimporte la démo pour obtenir les notifications détaillées.");
        if(action.Kills>16)throw new InvalidOperationException("Trop de notifications pour le rendu.");
        string font=Convert.ToBase64String(File.ReadAllBytes(DemoKillfeedAssets.FontPath));
        var notices=action.KillNotices.OrderBy(n=>n.Tick).ToArray();
        // Prevalidate every asset before hiding the game HUD.
        var pages=notices.Select(n=>Html(n,font)).ToArray();
        var rows=new List<KillfeedRow>();
        var web=new WebView2();
        var host=new Window{Width=1920,Height=80,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
            ShowActivated=false,ShowInTaskbar=false,Left=-10000,Top=-10000,Content=web};
        host.Show();
        try
        {
            await web.EnsureCoreWebView2Async().WaitAsync(TimeSpan.FromSeconds(20),token);
            var core=web.CoreWebView2;
            core.Settings.AreDevToolsEnabled=false;
            web.DefaultBackgroundColor=System.Drawing.Color.Transparent;
            await core.CallDevToolsProtocolMethodAsync("Emulation.setDeviceMetricsOverride","{\"width\":1920,\"height\":44,\"deviceScaleFactor\":1,\"mobile\":false}").WaitAsync(TimeSpan.FromSeconds(10),token);
            await core.CallDevToolsProtocolMethodAsync("Emulation.setDefaultBackgroundColorOverride","{\"color\":{\"r\":0,\"g\":0,\"b\":0,\"a\":0}}").WaitAsync(TimeSpan.FromSeconds(10),token);
            for(int i=0;i<pages.Length;i++)
            {
                token.ThrowIfCancellationRequested();
                var ready=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                void OnNavigation(object? sender,Microsoft.Web.WebView2.Core.CoreWebView2NavigationCompletedEventArgs e)=>ready.TrySetResult(e.IsSuccess);
                core.NavigationCompleted+=OnNavigation;
                try
                {
                    core.NavigateToString(pages[i]);
                    if(!await ready.Task.WaitAsync(TimeSpan.FromSeconds(15),token))throw new InvalidOperationException("Page killfeed non chargée.");
                }
                finally{core.NavigationCompleted-=OnNavigation;}
                bool loaded=false;
                for(int attempt=0;attempt<80;attempt++)
                {
                    string check=await core.ExecuteScriptAsync("document.fonts.status==='loaded' && document.fonts.check('17px Stratum') && [...document.images].every(i=>i.complete&&i.naturalWidth>0)").WaitAsync(TimeSpan.FromSeconds(3),token);
                    if(check=="true"){loaded=true;break;}
                    await Task.Delay(50,token);
                }
                if(!loaded)throw new InvalidOperationException("Police ou icône non chargée.");
                // The data-only document is rendered by the existing local WebView2 runtime.
                string screenshot=await core.CallDevToolsProtocolMethodAsync("Page.captureScreenshot","{\"format\":\"png\",\"fromSurface\":true,\"captureBeyondViewport\":true,\"clip\":{\"x\":0,\"y\":0,\"width\":1920,\"height\":44,\"scale\":1}}").WaitAsync(TimeSpan.FromSeconds(10),token);
                using var result=JsonDocument.Parse(screenshot);
                string png=Path.Combine(work,$"notice{i:D2}.png");
                File.WriteAllBytes(png,Convert.FromBase64String(result.RootElement.GetProperty("data").GetString()!));
                ValidatePng(png);
                rows.Add(new(png,DemoKillfeedTiming.Start(notices[i].Tick,segments)));
            }
            return rows;
        }
        finally{host.Close();web.Dispose();}
    }

    internal static async Task<(int Width,int Height)> VideoSizeAsync(string path,CancellationToken token)
    {
        var psi=new ProcessStartInfo(FFmpegLocator.Find("ffprobe.exe")){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(string arg in new[]{"-v","error","-select_streams","v:0","-show_entries","stream=width,height","-of","json",path})psi.ArgumentList.Add(arg);
        using var process=Process.Start(psi)??throw new InvalidOperationException("ffprobe indisponible.");
        var stdout=process.StandardOutput.ReadToEndAsync(token);
        var stderr=process.StandardError.ReadToEndAsync(token);
        try{await process.WaitForExitAsync(token).WaitAsync(TimeSpan.FromSeconds(10),token);}
        catch{if(!process.HasExited)process.Kill(true);throw;}
        string output=await stdout;string error=await stderr;
        if(process.ExitCode!=0)throw new InvalidOperationException("Dimensions vidéo : "+error);
        using var json=JsonDocument.Parse(output);
        var v=json.RootElement.GetProperty("streams")[0];
        int w=v.GetProperty("width").GetInt32(),h=v.GetProperty("height").GetInt32();
        if(w<=0||h<=0)throw new InvalidOperationException("Dimensions vidéo invalides.");
        return(w,h);
    }
}
