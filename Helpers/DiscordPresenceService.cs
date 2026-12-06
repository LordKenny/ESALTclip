using System.Diagnostics;
using System.Text;
using DiscordRPC;

namespace ClipForge.Helpers;

// Local IPC only. No account login, secrets, or Discord user token.
internal sealed class DiscordPresenceService : IDisposable
{
    // Public application identifier, not a credential.
    internal const string ApplicationId = "1579237176355463180";
    private DiscordRpcClient? _client;
    private (int Pid,string Name,string State)? _last;
    private (string Name,string State)? _raw;
    private (string Name,string State) _limited;
    private long _nextUpdate;
    private DateTime _started;
    private DateTime _nextAttempt;
    private bool _disposed;

    private static string Limit(string name)
    {
        // Discord's limit is UTF-8 bytes, not UTF-16 characters.
        var text=new StringBuilder();int bytes=0;
        foreach(var rune in name.Trim().EnumerateRunes())
        {
            if(Rune.IsControl(rune))continue;
            int len=rune.Utf8SequenceLength;
            if(bytes+len>120)break;
            text.Append(rune.ToString());bytes+=len;
        }
        return text.Length<2?"Jeu en cours":text.ToString();
    }

    internal string Update(bool enabled,DetectedGame? game,bool replay,string? match=null)
    {
        if(_disposed)return "Désactivé.";
        if(!enabled || game is null || (!game.LikelyGame && !game.Manual))
        {
            Stop();
            return !enabled?"Désactivé.":"En attente d’un jeu reconnu.";
        }
        if(string.IsNullOrWhiteSpace(ApplicationId))return "Identifiant de l’application Discord ESALT à configurer.";
        try
        {
            var raw=(Name:game.Name,State:match??(replay?"Replay instantané actif":"Session de jeu"));
            if(_raw!=raw)
            {
                _limited=(Limit(raw.Name),Limit(raw.State));
                _raw=raw;
            }
            var desired=(game.Pid,_limited.Name,_limited.State);
            if(_client is null)
            {
                if(DateTime.UtcNow<_nextAttempt)return "En attente de Discord.";
                _nextAttempt=DateTime.UtcNow.AddSeconds(15);
                _client=new DiscordRpcClient(ApplicationId);
                if(!_client.Initialize()){Stop();return "Connexion Discord indisponible.";}
            }
            if(_last!=desired&&(_last is null||_last.Value.Pid!=game.Pid||Environment.TickCount64>=_nextUpdate))
            {
                if(_last is null||_last.Value.Pid!=game.Pid)_started=DateTime.UtcNow;
                _client.SetPresence(new RichPresence
                {
                    Details=desired.Item2,
                    State=desired.Item3,
                    Timestamps=new Timestamps(_started),
                    Assets=new Assets{LargeImageKey="esalt",LargeImageText="ESALT Clip"}
                });
                _last=desired;
                _nextUpdate=Environment.TickCount64+5000;
            }
            return "Activité préparée · Discord doit être ouvert et le partage d’activité autorisé.";
        }
        catch(Exception ex)
        {
            Debug.WriteLine("Discord Rich Presence: "+ex.Message);
            Stop();
            _nextAttempt=DateTime.UtcNow.AddSeconds(15);
            return "Discord indisponible. Nouvelle tentative automatique.";
        }
    }

    private void Stop()
    {
        var client=_client;_client=null;_last=null;
        if(client is null)return;
        try{client.ClearPresence();}catch(Exception ex){Debug.WriteLine(ex);}
        try{client.Dispose();}catch(Exception ex){Debug.WriteLine(ex);}
    }

    public void Dispose(){if(_disposed)return;_disposed=true;Stop();}
}
