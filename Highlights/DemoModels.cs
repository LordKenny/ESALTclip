using System.ComponentModel;
using System.Text.Json.Serialization;
using System.Windows.Media.Imaging;

namespace ClipForge.Highlights;

internal sealed class DemoPlayer : INotifyPropertyChanged
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public int Kills { get; set; }
    public string Initial => string.IsNullOrWhiteSpace(Name) ? "?" : Name[..1].ToUpperInvariant();
    public string KillLabel => $"{Kills} kills";
    private BitmapSource? _avatar;
    [JsonIgnore]
    public BitmapSource? Avatar
    {
        get => _avatar;
        set { _avatar=value; PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(nameof(Avatar))); }
    }
    public event PropertyChangedEventHandler? PropertyChanged;
}
internal sealed record DemoKillNotice(int Tick,string Attacker,string Victim,string Weapon,string AttackerSide,string VictimSide,bool Headshot,bool Blind,bool NoScope,bool Smoke,bool Penetrate,string Assister,string AssisterSide,bool FlashAssist);
internal sealed record DemoAction(string PlayerId,int Round,int Kills,int Headshots,int FirstTick,int LastTick,int FirstFrame,int LastFrame,double StartSeconds,double EndSeconds,string[] Weapons)
{
    public DemoKillNotice[] KillNotices { get; init; } = [];
    public int[] KillTicks { get; init; } = [];
    public double TickRate { get; init; }
    public string Title => Kills >= 5 ? $"ACE / {Kills}K" : $"{Kills}K";
    public string RoundLabel => $"Round {Round}";
    public string TimeLabel => $"{TimeSpan.FromSeconds(Math.Max(0,StartSeconds)):hh\\:mm\\:ss} – {TimeSpan.FromSeconds(Math.Max(0,EndSeconds)):hh\\:mm\\:ss}";
    public string Detail => $"{Headshots} HS · {string.Join(", ",Weapons)} · tick {FirstTick}–{LastTick}";
}
internal sealed record DemoResult(DemoPlayer[] Players,DemoAction[] Actions)
{
    public DemoAction[]? AllActions { get; init; }
}
