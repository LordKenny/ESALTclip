using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using ClipForge.Helpers;

namespace ClipForge.Highlights;

internal static class ValveReplayDownload
{
    internal static bool Valid(Uri? u)=>ValveReplayUrl.Valid(u);
    private static bool IsDemo(string path)
    {
        try{using var f=File.OpenRead(path);if(f.Length<8||f.Length>4L*1024*1024*1024)return false;byte[] h=new byte[8];f.ReadExactly(h);return System.Text.Encoding.ASCII.GetString(h,0,7)=="PBDEMS2";}
        catch(IOException){return false;}
    }
    private static async Task<HttpResponseMessage> RequestAsync(HttpClient client,Uri uri,CancellationToken ct)
    {
        for(int i=0;i<5;i++)
        {
            CaptureDiagnostics.Write($"Steam replay request: {uri.Scheme}://{uri.IdnHost}");
            var response=await client.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,ct);
            CaptureDiagnostics.Write($"Steam replay HTTP {(int)response.StatusCode}");
            if((int)response.StatusCode is 301 or 302 or 303 or 307 or 308)
            {
                using(response){uri=ValveReplayUrl.Redirect(uri,response.Headers.Location);}
                continue;
            }
            return response;
        }
        throw new InvalidOperationException("Trop de redirections Valve.");
    }
    internal static async Task<string> FetchAsync(string url,Action<string> progress,CancellationToken token)
    {
        if(!Uri.TryCreate(url,UriKind.Absolute,out var uri)||!Valid(uri))throw new InvalidOperationException("Lien de replay Valve non reconnu.");
        string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ClipForge","SteamDemos");
        Directory.CreateDirectory(root);
        string cached=Path.Combine(root,ValveReplayUrl.CacheKey(uri)+".dem");
        if(IsDemo(cached)){progress("Démo déjà téléchargée · cache local");return cached;}
        string output=Path.Combine(root,Guid.NewGuid().ToString("N")+".dem");
        string archive=output+".bz2";
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(8));var ct=timeout.Token;
        try
        {
            // HTTP replay files carry no credentials. Restrict both original and redirect destinations.
            using var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,UseDefaultCredentials=false}){Timeout=Timeout.InfiniteTimeSpan};
            client.DefaultRequestHeaders.UserAgent.ParseAdd("ESALTClip/0.6.28");
            using var response=await RequestAsync(client,uri,ct);
            if(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)throw new InvalidOperationException($"Valve HTTP {(int)response.StatusCode} : fichier absent ou expiré.");
            if(!response.IsSuccessStatusCode)throw new InvalidOperationException($"Valve HTTP {(int)response.StatusCode} ({response.ReasonPhrase}).");
            const long limit=4L*1024*1024*1024;
            if(response.Content.Headers.ContentLength>limit)throw new InvalidOperationException("Archive trop volumineuse.");
            await using(var input=await response.Content.ReadAsStreamAsync(ct))
            await using(var file=new FileStream(archive,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true))
            {
                byte[] magic=new byte[3];await input.ReadExactlyAsync(magic.AsMemory(),ct);
                if(magic[0]!=(byte)'B'||magic[1]!=(byte)'Z'||magic[2]!=(byte)'h')throw new InvalidOperationException("Valve n’a pas renvoyé une archive BZip2 valide.");
                await file.WriteAsync(magic.AsMemory(),ct);
                byte[] buffer=new byte[65536];long total=3;int n;long next=0;
                while((n=await input.ReadAsync(buffer.AsMemory(),ct))>0)
                {
                    total+=n;if(total>limit)throw new InvalidOperationException("Archive trop volumineuse.");
                    await file.WriteAsync(buffer.AsMemory(0,n),ct);
                    if(total>=next){progress($"Téléchargement Valve : {total/1048576.0:F1} Mio");next=total+1048576;}
                }
                if(response.Content.Headers.ContentLength is long expected&&total!=expected)throw new IOException("Téléchargement incomplet.");
            }
            progress("Décompression locale de la démo…");
            var psi=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"Highlights","EsaltDemoParser.exe")){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true};
            foreach(string arg in new[]{"--unpack-bz2",archive,output})psi.ArgumentList.Add(arg);
            using var p=Process.Start(psi)??throw new InvalidOperationException("Décompresseur absent.");
            var errors=BoundedToolOutput.ReadAsync(p.StandardError,2048,keepTail:true);
            try{await p.WaitForExitAsync(ct);}catch(OperationCanceledException){if(!p.HasExited)p.Kill(true);await p.WaitForExitAsync();await errors;throw;}
            if(p.ExitCode!=0)throw new InvalidOperationException("Décompression : "+(await errors).Text);
            await errors;
            if(!IsDemo(output))throw new InvalidOperationException("Démo CS2 invalide après décompression.");
            ct.ThrowIfCancellationRequested();
            File.Move(output,cached,true);
            CaptureDiagnostics.Write("Steam replay downloaded and unpacked successfully.");
            return cached;
        }
        catch(OperationCanceledException) when(!token.IsCancellationRequested){throw new TimeoutException("Téléchargement/décompression Valve : délai de 8 minutes dépassé.");}
        catch(HttpRequestException ex){throw new IOException("Connexion au serveur de replay Valve : "+ex.Message,ex);}
        finally
        {
            try{File.Delete(archive);}catch(IOException){}catch(UnauthorizedAccessException){}
            try{File.Delete(output);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
}
