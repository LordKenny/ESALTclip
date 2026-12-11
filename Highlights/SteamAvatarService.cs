using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;
using System.Xml;

namespace ClipForge.Highlights;

// Public Steam profile lookup. Only known Steam hosts, no demo data or credentials.
internal static class SteamAvatarService
{
    private static readonly HttpClient Http=new(new HttpClientHandler
    {
        AllowAutoRedirect=false,UseCookies=false,AutomaticDecompression=DecompressionMethods.All
    }){Timeout=TimeSpan.FromSeconds(8),MaxResponseContentBufferSize=2*1024*1024};
    private static readonly Dictionary<string,BitmapSource> Cache=new();
    private static readonly object Gate=new();
    private static readonly SemaphoreSlim Limit=new(3,3);

    private static bool SafeUri(Uri uri) => uri.Scheme=="https" && uri.IsDefaultPort && string.IsNullOrEmpty(uri.UserInfo);
    private static bool ProfileHost(Uri uri) => SafeUri(uri)&&uri.Host=="steamcommunity.com"&&
        (uri.AbsolutePath.StartsWith("/profiles/",StringComparison.Ordinal)||uri.AbsolutePath.StartsWith("/id/",StringComparison.Ordinal));
    private static bool AvatarHost(Uri uri) => SafeUri(uri)&&
        (uri.Host=="avatars.steamstatic.com"||uri.Host=="avatars.akamai.steamstatic.com"||
         uri.Host=="avatars.cloudflare.steamstatic.com"||uri.Host=="avatars.fastly.steamstatic.com"||
         uri.Host=="steamcdn-a.akamaihd.net"||uri.Host=="cdn.cloudflare.steamstatic.com"||
         uri.Host=="cdn.akamai.steamstatic.com"||uri.Host=="cdn.fastly.steamstatic.com");
    private static readonly Regex AvatarFile=new(@"(?:^|/)[a-f0-9]{40}(?:_medium|_full)?\.jpg$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));

    private static Uri? AvatarUri(string? value)
    {
        if(!Uri.TryCreate(value?.Trim(),UriKind.Absolute,out var uri))return null;
        if(uri.Scheme=="http"&&uri.IsDefaultPort)
            uri=new UriBuilder(uri){Scheme="https",Port=-1}.Uri;
        return AvatarHost(uri)&&AvatarFile.IsMatch(uri.AbsolutePath)?uri:null;
    }

    private static async Task<HttpResponseMessage> FetchAsync(Uri uri,Func<Uri,bool> allowed,CancellationToken token)
    {
        for(int i=0;i<4;i++)
        {
            if(!allowed(uri))throw new InvalidOperationException("Steam redirect rejected");
            using var request=new HttpRequestMessage(HttpMethod.Get,uri);
            request.Headers.UserAgent.ParseAdd("ESALTClip/1.0");
            var response=await Http.SendAsync(request,token).ConfigureAwait(false);
            if((int)response.StatusCode is >=300 and <400)
            {
                var location=response.Headers.Location;
                response.Dispose();
                if(location is null)throw new InvalidOperationException("Empty Steam redirect");
                uri=location.IsAbsoluteUri?location:new Uri(uri,location);
                continue;
            }
            if(!response.IsSuccessStatusCode)
            {
                var code=response.StatusCode;
                response.Dispose();
                throw new HttpRequestException("Steam HTTP "+(int)code,null,code);
            }
            return response;
        }
        throw new InvalidOperationException("Too many Steam redirects");
    }

    private static Uri? FromXml(string xml)
    {
        using var reader=XmlReader.Create(new StringReader(xml),new XmlReaderSettings
        {
            DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=2*1024*1024
        });
        Uri? fallback=null;
        while(!reader.EOF)
        {
            if(reader.NodeType==XmlNodeType.Element&&reader.LocalName is "avatarMedium" or "avatarFull" or "avatarIcon")
            {
                string kind=reader.LocalName;
                var uri=AvatarUri(reader.ReadElementContentAsString());
                if(uri is not null&&kind=="avatarMedium")return uri;
                fallback??=uri;
                continue;
            }
            reader.Read();
        }
        return fallback;
    }

    private static Uri? FromHtml(string html)
    {
        // Inspect only the profile avatar block, not friends or comments.
        int start=html.IndexOf("playerAvatarAutoSizeInner",StringComparison.OrdinalIgnoreCase);
        if(start<0)return null;
        string block=html.Substring(start,Math.Min(12000,html.Length-start));
        int end=block.IndexOf("</div>",StringComparison.OrdinalIgnoreCase);
        if(end>=0)block=block[..end];
        foreach(Match m in Regex.Matches(block,@"https?://[^""'\s<>]+",RegexOptions.IgnoreCase,TimeSpan.FromMilliseconds(100)))
        {
            var uri=AvatarUri(WebUtility.HtmlDecode(m.Value));
            if(uri is not null)return uri;
        }
        return null;
    }

    internal static async Task<BitmapSource?> GetAsync(string id,CancellationToken token)
    {
        if(id.Length!=17||!ulong.TryParse(id,out ulong steamId)||steamId<76561197960265728UL)return null;
        lock(Gate)if(Cache.TryGetValue(id,out var cached))return cached;
        await Limit.WaitAsync(token).ConfigureAwait(false);
        try
        {
            lock(Gate)if(Cache.TryGetValue(id,out var cached))return cached;
            string profile="https://steamcommunity.com/profiles/"+id+"/";
            Uri? uri=null;
            try
            {
                using var xml=await FetchAsync(new Uri(profile+"?xml=1"),ProfileHost,token).ConfigureAwait(false);
                uri=FromXml(await xml.Content.ReadAsStringAsync(token).ConfigureAwait(false));
            }
            catch(OperationCanceledException) when(token.IsCancellationRequested){throw;}
            catch(Exception ex){System.Diagnostics.Debug.WriteLine("Steam avatar XML: "+ex.Message);}
            if(uri is null)
            {
                using var html=await FetchAsync(new Uri(profile+"?l=english"),ProfileHost,token).ConfigureAwait(false);
                uri=FromHtml(await html.Content.ReadAsStringAsync(token).ConfigureAwait(false));
            }
            if(uri is null)return null;
            using var response=await FetchAsync(uri,AvatarHost,token).ConfigureAwait(false);
            var bytes=await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
            if(bytes.Length<3||bytes.Length>512*1024||bytes[0]!=0xff||bytes[1]!=0xd8)return null;
            using var stream=new MemoryStream(bytes);
            var image=new BitmapImage();
            image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;
            image.DecodePixelWidth=64;image.StreamSource=stream;image.EndInit();image.Freeze();
            lock(Gate)
            {
                if(Cache.Count>=128)Cache.Clear();
                Cache[id]=image;
            }
            return image;
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested){throw;}
        catch(Exception ex){System.Diagnostics.Debug.WriteLine("Steam avatar: "+ex.Message);return null;}
        finally{Limit.Release();}
    }
}
