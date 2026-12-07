using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace ClipForge.Helpers;

// Local-only, bounded HTTP receiver. No firewall opening or administrator
// privileges needed. Request bodies/Steam IDs are never logged or retained.
internal sealed class Cs2GsiReceiver : IDisposable
{
    internal const int Port=27843;
    private sealed record Snapshot(string? Summary,long Received);
    private TcpListener? _listener;
    private CancellationTokenSource? _cancel;
    private Snapshot? _snapshot;
    private string _token="";
    private long _nextAttempt;
    internal bool Running=>_listener is not null;
    internal string? Current
    {
        get
        {
            var value=Volatile.Read(ref _snapshot);
            return value is not null&&Environment.TickCount64-value.Received<=30000?value.Summary:null;
        }
    }

    internal bool Start(string token)
    {
        if(!Cs2MatchState.ValidToken(token))return false;
        if(Running&&_token==token)return true;
        if(Environment.TickCount64<_nextAttempt)return false;
        Stop();
        _nextAttempt=Environment.TickCount64+10000;
        var listener=new TcpListener(IPAddress.Loopback,Port);
        try
        {
            listener.ExclusiveAddressUse=true;
            listener.Start(4);
            var cancel=new CancellationTokenSource();
            _listener=listener;_cancel=cancel;_token=token;
            var session=cancel.Token;
            _=Task.Run(()=>LoopAsync(listener,token,session));
            return true;
        }
        catch(Exception ex){listener.Stop();Debug.WriteLine("CS2 GSI: "+ex.Message);return false;}
    }

    private async Task LoopAsync(TcpListener listener,string token,CancellationToken cancel)
    {
        // One request at a time: reuse a bounded receive buffer for this listener.
        byte[] buffer = new byte[8192 + 65536];
        while(!cancel.IsCancellationRequested)
        {
            try
            {
                using var client=await listener.AcceptTcpClientAsync(cancel);
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancel);
                deadline.CancelAfter(TimeSpan.FromSeconds(4));
                using var stream=client.GetStream();
                await ReceiveAsync(stream,buffer,token,cancel,deadline.Token);
            }
            catch(OperationCanceledException){if(cancel.IsCancellationRequested)break;}
            catch(Exception ex){if(cancel.IsCancellationRequested)break;Debug.WriteLine("CS2 GSI: "+ex.GetType().Name);}
        }
    }

    private async Task ReceiveAsync(NetworkStream stream,byte[] buffer,string token,CancellationToken session,CancellationToken deadline)
    {
        const int maxHeader=8192,maxBody=65536;
        int used=0,headerEnd=-1;
        while(headerEnd<0&&used<maxHeader)
        {
            int read=await stream.ReadAsync(buffer.AsMemory(used,maxHeader-used),deadline);
            if(read==0)return;
            used+=read;
            for(int i=3;i<used;i++)
                if(buffer[i-3]==13&&buffer[i-2]==10&&buffer[i-1]==13&&buffer[i]==10){headerEnd=i+1;break;}
        }
        if(headerEnd<0)return;
        string[] lines=Encoding.ASCII.GetString(buffer,0,headerEnd).Split("\r\n",StringSplitOptions.None);
        if(lines.Length==0||!(lines[0]=="POST /esalt/cs2 HTTP/1.1"||lines[0]=="POST /esalt/cs2 HTTP/1.0"))
        {await Reply(stream,404,deadline);return;}
        int length=-1;bool expect=false;
        foreach(string line in lines.Skip(1))
        {
            int colon=line.IndexOf(':');
            if(colon<1)continue;
            string key=line[..colon].Trim(),value=line[(colon+1)..].Trim();
            if(key.Equals("Content-Length",StringComparison.OrdinalIgnoreCase))
            {
                if(length!=-1||!int.TryParse(value,out length)||length<=0||length>maxBody){await Reply(stream,400,deadline);return;}
            }
            else if(key.Equals("Transfer-Encoding",StringComparison.OrdinalIgnoreCase)){await Reply(stream,400,deadline);return;}
            else if(key.Equals("Expect",StringComparison.OrdinalIgnoreCase)&&value.Equals("100-continue",StringComparison.OrdinalIgnoreCase))expect=true;
        }
        if(length<=0){await Reply(stream,400,deadline);return;}
        if(expect&&used<headerEnd+length)await stream.WriteAsync("HTTP/1.1 100 Continue\r\n\r\n"u8.ToArray(),deadline);
        int target=headerEnd+length;
        while(used<target)
        {
            int read=await stream.ReadAsync(buffer.AsMemory(used,target-used),deadline);
            if(read==0)return;
            used+=read;
        }
        if(!Cs2MatchState.TryParse(buffer.AsMemory(headerEnd,length),token,out string? summary))
        {await Reply(stream,403,deadline);return;}
        if(!session.IsCancellationRequested)
            Volatile.Write(ref _snapshot,new Snapshot(summary,Environment.TickCount64));
        await Reply(stream,200,deadline);
    }

    private static async Task Reply(NetworkStream stream,int code,CancellationToken cancel)
    {
        string reason=code==200?"OK":code==403?"Forbidden":code==404?"Not Found":"Bad Request";
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {code} {reason}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"),cancel);
    }

    internal void Clear()=>Volatile.Write(ref _snapshot,null);
    internal void Stop()
    {
        var cancel=_cancel;_cancel=null;
        if(cancel is not null){cancel.Cancel();cancel.Dispose();}
        _listener?.Stop();_listener=null;_token="";
        Clear();
    }
    public void Dispose()=>Stop();
}
