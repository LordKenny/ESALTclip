using System.IO;
using System.Net.Http;
using System.Windows.Media.Imaging;
using System.Xml;

namespace ClipForge.Highlights;

// Public Steam profile lookup, never sends demo data or credentials.
internal static class SteamAvatarService
{
    private static readonly HttpClient Http=new(new HttpClientHandler
    {
        AllowAutoRedirect=false,UseCookies=false
    }){Timeout=TimeSpan.FromSeconds(7),MaxResponseContentBufferSize=512*1024};
    private static readonly Dictionary<string,BitmapSource> Cache=new();
    private static readonly object Gate=new();
    private static readonly SemaphoreSlim Limit=new(3,3);

    private static bool AvatarHost(Uri uri) => uri.Scheme=="https" && uri.IsDefaultPort &&
        string.IsNullOrEmpty(uri.UserInfo) &&
        (uri.Host=="avatars.steamstatic.com"||uri.Host=="avatars.akamai.steamstatic.com"||
         uri.Host=="avatars.cloudflare.steamstatic.com"||uri.Host=="steamcdn-a.akamaihd.net"||
         uri.Host=="cdn.cloudflare.steamstatic.com"||uri.Host=="cdn.akamai.steamstatic.com");

    internal static async Task<BitmapSource?> GetAsync(string id,CancellationToken token)
    {
        if(id.Length!=17||!ulong.TryParse(id,out ulong steamId)||steamId<76561197960265728UL)return null;
        lock(Gate)if(Cache.TryGetValue(id,out var cached))return cached;
        await Limit.WaitAsync(token);
        try
        {
            lock(Gate)if(Cache.TryGetValue(id,out var cached))return cached;
            var xml=await Http.GetStringAsync("https://steamcommunity.com/profiles/"+id+"?xml=1",token);
            using var reader=XmlReader.Create(new StringReader(xml),new XmlReaderSettings
            {
                DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=512*1024
            });
            string? url=null;
            while(reader.Read())
            {
                if(reader.NodeType==XmlNodeType.Element&&reader.LocalName=="avatarMedium")
                {url=reader.ReadElementContentAsString();break;}
            }
            if(!Uri.TryCreate(url,UriKind.Absolute,out var uri)||!AvatarHost(uri))return null;
            var bytes=await Http.GetByteArrayAsync(uri,token);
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
        catch(Exception){return null;}
        finally{Limit.Release();}
    }
}
