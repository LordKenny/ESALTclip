using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;

namespace ClipForge.Highlights;

internal static class ValveReplayDownload
{
    internal static bool Valid(Uri? u)=>u is not null&&u.Scheme=="https"&&u.IsDefaultPort&&u.UserInfo.Length==0&&
        Regex.IsMatch(u.IdnHost,@"\Areplay[0-9]+\.valve\.net\z",RegexOptions.CultureInvariant)&&
        Regex.IsMatch(u.AbsolutePath,@"\A/730/[a-zA-Z0-9_-]+\.dem\.bz2\z",RegexOptions.CultureInvariant)&&u.Query.Length==0&&u.Fragment.Length==0;
    internal static async Task<string> FetchAsync(string url,Action<string> progress,CancellationToken token)
    {
        if(!Uri.TryCreate(url,UriKind.Absolute,out var uri)||!Valid(uri))throw new InvalidOperationException("Lien de replay Valve non reconnu.");
        string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ClipForge","SteamDemos");
        Directory.CreateDirectory(root);
        string output=Path.Combine(root,Guid.NewGuid().ToString("N")+".dem");
        string archive=output+".bz2";
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(8));var ct=timeout.Token;
        try
        {
            using var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false});
            using var response=await client.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,ct);
            if(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)throw new InvalidOperationException("Démo expirée ou indisponible chez Valve.");
            response.EnsureSuccessStatusCode();
            const long limit=4L*1024*1024*1024;
            if(response.Content.Headers.ContentLength>limit)throw new InvalidOperationException("Archive trop volumineuse.");
            await using(var input=await response.Content.ReadAsStreamAsync(ct))
            await using(var file=new FileStream(archive,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true))
            {
                byte[] buffer=new byte[65536];long total=0;int n;long next=0;
                while((n=await input.ReadAsync(buffer.AsMemory(),ct))>0)
                {
                    total+=n;if(total>limit)throw new InvalidOperationException("Archive trop volumineuse.");
                    await file.WriteAsync(buffer.AsMemory(0,n),ct);
                    if(total>=next){progress($"Téléchargement Valve : {total/1048576.0:F1} Mio");next=total+1048576;}
                }
            }
            progress("Décompression locale de la démo…");
            var psi=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"Highlights","EsaltDemoParser.exe")){UseShellExecute=false,CreateNoWindow=true};
            foreach(string arg in new[]{"--unpack-bz2",archive,output})psi.ArgumentList.Add(arg);
            using var p=Process.Start(psi)??throw new InvalidOperationException("Décompresseur absent.");
            try{await p.WaitForExitAsync(ct);}catch(OperationCanceledException){if(!p.HasExited)p.Kill(true);await p.WaitForExitAsync();throw;}
            if(p.ExitCode!=0)throw new InvalidOperationException("Décompression échouée.");
            using(var f=File.OpenRead(output)){byte[] header=new byte[8];f.ReadExactly(header);if(System.Text.Encoding.ASCII.GetString(header,0,7)!="PBDEMS2")throw new InvalidOperationException("Démo CS2 invalide.");}
            return output;
        }
        catch{try{File.Delete(output);}catch(IOException){}throw;}
        finally{try{File.Delete(archive);}catch(IOException){}}
    }
}
