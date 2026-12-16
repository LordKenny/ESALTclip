package main
import "testing"
func TestGroupsByPlayerAndRound(t *testing.T){
 a:=newAnalyzer()
 a.players["1"]=&Player{ID:"1",Name:"Same name"}
 a.players["2"]=&Player{ID:"2",Name:"Same name"}
 a.serial=1
 a.kill("1",1,100,10,1,true,"AK-47",KillNotice{Tick:100,Victim:"Opponent",AttackerSide:"CT",Headshot:true})
 a.kill("2",1,101,11,1.1,false,"AWP")
 a.kill("1",1,200,20,2,false,"AK-47")
 a.kill("2",1,300,30,3,true,"AWP")
 a.serial=2
 a.kill("1",2,400,40,4,false,"AK-47")
 r:=a.result()
 if len(r.AllActions)!=3||r.AllActions[2].Kills!=1{t.Fatal(r.AllActions)}
 if len(r.Players)!=2||len(r.Actions)!=2{t.Fatalf("unexpected result %+v",r)}
 if r.Actions[0].PlayerID!="1"||r.Actions[0].Kills!=2||r.Actions[0].Headshots!=1||r.Actions[0].LastFrame!=20{t.Fatal(r.Actions[0])}
 if r.Actions[1].PlayerID!="2"||r.Actions[1].Kills!=2{t.Fatal(r.Actions[1])}
 if len(r.Actions[0].KillTicks)!=2||r.Actions[0].KillTicks[0]!=100||r.Actions[0].KillTicks[1]!=200{t.Fatal(r.Actions[0].KillTicks)}
 if len(r.Actions[0].KillNotices)!=1||r.Actions[0].KillNotices[0].Victim!="Opponent"||!r.Actions[0].KillNotices[0].Headshot{t.Fatal(r.Actions[0].KillNotices)}
 if r.Players[0].Kills!=3{t.Fatal(r.Players[0])}
}
