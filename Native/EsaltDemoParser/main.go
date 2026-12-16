package main

import (
 "compress/bzip2"
 "encoding/json"
 "fmt"
 "io"
 "os"
 "sort"
 "strconv"
 dem "github.com/markus-wa/demoinfocs-golang/v5/pkg/demoinfocs"
 "github.com/markus-wa/demoinfocs-golang/v5/pkg/demoinfocs/common"
 "github.com/markus-wa/demoinfocs-golang/v5/pkg/demoinfocs/events"
)

type Player struct { ID string `json:"id"`; Name string `json:"name"`; Kills int `json:"kills"` }
type KillNotice struct {
 Tick int `json:"tick"`
 Attacker string `json:"attacker"`
 Victim string `json:"victim"`
 Weapon string `json:"weapon"`
 AttackerSide string `json:"attackerSide"`
 VictimSide string `json:"victimSide"`
 Headshot bool `json:"headshot"`
 Blind bool `json:"blind"`
 NoScope bool `json:"noscope"`
 Smoke bool `json:"smoke"`
 Penetrate bool `json:"penetrate"`
 Assister string `json:"assister"`
 AssisterSide string `json:"assisterSide"`
 FlashAssist bool `json:"flashAssist"`
}
type Action struct {
 PlayerID string `json:"playerId"`
 Round int `json:"round"`
 Kills int `json:"kills"`
 Headshots int `json:"headshots"`
 FirstTick int `json:"firstTick"`
 LastTick int `json:"lastTick"`
 FirstFrame int `json:"firstFrame"`
 LastFrame int `json:"lastFrame"`
 StartSeconds float64 `json:"startSeconds"`
 EndSeconds float64 `json:"endSeconds"`
 Weapons []string `json:"weapons"`
 KillTicks []int `json:"killTicks"`
 KillNotices []KillNotice `json:"killNotices"`
 TickRate float64 `json:"tickRate"`
}
type Result struct { Players []Player `json:"players"`; Actions []Action `json:"actions"`; AllActions []Action `json:"allActions"` }
type groupKey struct { id string; serial int }
type analyzer struct { players map[string]*Player; groups map[groupKey]*Action; serial int }
func newAnalyzer() *analyzer {return &analyzer{players:map[string]*Player{},groups:map[groupKey]*Action{}}}
func playerID(p *common.Player) string {
 if p==nil || p.IsBot || p.SteamID64==0{return ""}
 return strconv.FormatUint(p.SteamID64,10)
}
func (a *analyzer) remember(p *common.Player) string {
 id:=playerID(p);if id==""{return ""}
 if a.players[id]==nil {if len(a.players)>=256{return ""};a.players[id]=&Player{ID:id}}
 if p.Name!=""{a.players[id].Name=p.Name}
 return id
}
func (a *analyzer) kill(id string,round,tick,frame int,seconds float64,headshot bool,weapon string,notices ...KillNotice){
 if id==""||a.players[id]==nil||tick<0||frame<0||seconds<0{return}
 a.players[id].Kills++
 key:=groupKey{id,a.serial}
 g:=a.groups[key]
 if g==nil {
  if len(a.groups)>=16000{return}
  g=&Action{PlayerID:id,Round:round,FirstTick:tick,FirstFrame:frame,StartSeconds:seconds,Weapons:[]string{}}
  a.groups[key]=g
 }
 g.KillTicks=append(g.KillTicks,tick)
 if len(notices)>0 { g.KillNotices=append(g.KillNotices,notices[0]) }
 g.Kills++;if headshot{g.Headshots++}
 g.LastTick=tick;g.LastFrame=frame;g.EndSeconds=seconds
 if weapon!=""{found:=false;for _,w:=range g.Weapons{if w==weapon{found=true;break}};if !found{g.Weapons=append(g.Weapons,weapon)}}
}
func (a *analyzer) result() Result {
 r:=Result{Players:[]Player{},Actions:[]Action{},AllActions:[]Action{}}
 for _,p:=range a.players{r.Players=append(r.Players,*p)}
 for _,g:=range a.groups{r.AllActions=append(r.AllActions,*g);if g.Kills>=2{r.Actions=append(r.Actions,*g)}}
 sort.Slice(r.Players,func(i,j int)bool{return r.Players[i].ID<r.Players[j].ID})
 sort.Slice(r.Actions,func(i,j int)bool{if r.Actions[i].FirstFrame==r.Actions[j].FirstFrame{return r.Actions[i].PlayerID<r.Actions[j].PlayerID};return r.Actions[i].FirstFrame<r.Actions[j].FirstFrame})
 sort.Slice(r.AllActions,func(i,j int)bool{if r.AllActions[i].FirstFrame==r.AllActions[j].FirstFrame{return r.AllActions[i].PlayerID<r.AllActions[j].PlayerID};return r.AllActions[i].FirstFrame<r.AllActions[j].FirstFrame})
 return r
}
func side(p *common.Player) string {
 if p!=nil && p.Team==common.TeamCounterTerrorists{return "CT"}
 if p!=nil && p.Team==common.TeamTerrorists{return "T"}
 return ""
}
func analyze(f io.Reader)(Result,error){
 p:=dem.NewParser(f);defer p.Close()
 a:=newAnalyzer()
 gs:=p.GameState()
 rememberPlaying:=func(){for _,player:=range gs.Participants().Playing(){a.remember(player)}}
 p.RegisterEventHandler(func(e events.RoundStart){if !gs.IsWarmupPeriod(){a.serial++;rememberPlaying()}})
 p.RegisterEventHandler(func(e events.RoundFreezetimeEnd){if !gs.IsWarmupPeriod(){rememberPlaying()}})
 p.RegisterEventHandler(func(e events.Kill){
  if gs.IsWarmupPeriod()||!gs.IsMatchStarted(){return}
  if e.Killer==nil||e.Victim==nil||e.Killer==e.Victim||e.Killer.Team==e.Victim.Team{return}
  if e.Killer.Team!=common.TeamTerrorists&&e.Killer.Team!=common.TeamCounterTerrorists{return}
  if e.Victim.Team!=common.TeamTerrorists&&e.Victim.Team!=common.TeamCounterTerrorists{return}
  id:=a.remember(e.Killer);a.remember(e.Victim)
  weapon:="";if e.Weapon!=nil{weapon=e.Weapon.String()}
  notice:=KillNotice{Tick:gs.IngameTick(),Attacker:e.Killer.Name,Victim:e.Victim.Name,Weapon:weapon,AttackerSide:side(e.Killer),VictimSide:side(e.Victim),Headshot:e.IsHeadshot,Blind:e.AttackerBlind,NoScope:e.NoScope,Smoke:e.ThroughSmoke,Penetrate:e.PenetratedObjects>0,FlashAssist:e.AssistedFlash}
  if e.Assister!=nil {notice.Assister=e.Assister.Name;notice.AssisterSide=side(e.Assister)}
  a.kill(id,gs.TotalRoundsPlayed()+1,gs.IngameTick(),p.CurrentFrame(),p.CurrentTime().Seconds(),e.IsHeadshot,weapon,notice)
 })
 if err:=p.ParseToEnd();err!=nil{return Result{},err}
 rememberPlaying()
 r:=a.result()
 for i:=range r.Actions {r.Actions[i].TickRate=p.TickRate()}
 for i:=range r.AllActions {r.AllActions[i].TickRate=p.TickRate()}
 return r,nil
}
func unpack(input,output string) error {
 f,err:=os.Open(input);if err!=nil{return err};defer f.Close()
 out,err:=os.OpenFile(output,os.O_CREATE|os.O_EXCL|os.O_WRONLY,0600);if err!=nil{return err}
 const limit int64=4*1024*1024*1024
 n,err:=io.Copy(out,io.LimitReader(bzip2.NewReader(f),limit+1))
 closeErr:=out.Close()
 if err!=nil||closeErr!=nil||n>limit{os.Remove(output);return fmt.Errorf("invalid or oversized demo archive: %v %v",err,closeErr)}
 return nil
}
func run() error {
 if len(os.Args)==4&&os.Args[1]=="--unpack-bz2"{return unpack(os.Args[2],os.Args[3])}
 if len(os.Args)!=3{return fmt.Errorf("usage: EsaltDemoParser input.dem output.json")}
 f,err:=os.Open(os.Args[1]);if err!=nil{return err};defer f.Close()
 var magic [8]byte
 if _,err=io.ReadFull(f,magic[:]);err!=nil{return err}
 if string(magic[:7])!="PBDEMS2"{return fmt.Errorf("CS2 Source 2 demo required (PBDEMS2)")}
 if _,err=f.Seek(0,io.SeekStart);err!=nil{return err}
 result,err:=analyze(f);if err!=nil{return err}
 out,err:=os.OpenFile(os.Args[2],os.O_CREATE|os.O_EXCL|os.O_WRONLY,0600);if err!=nil{return err}
 if err=json.NewEncoder(out).Encode(result);err!=nil{out.Close();os.Remove(os.Args[2]);return err}
 return out.Close()
}
func main(){if err:=run();err!=nil{fmt.Fprintln(os.Stderr,err);os.Exit(1)}}
