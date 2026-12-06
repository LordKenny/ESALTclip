using ClipForge.Helpers;
static void Check(bool ok,string message)
{
    if(!ok)throw new Exception(message);
    Console.WriteLine("PASS "+message);
}
Check(!GameDetectionRules.IsIgnored("unknown_indie", @"D:\Portable\unknown_indie.exe"),"Unknown executable is not excluded");
Check(GameDetectionRules.LooksLikeGame(@"D:\Portable\unknown_indie.exe",true,""),"Fullscreen unknown game");
Check(GameDetectionRules.LooksLikeGame(@"D:\SteamLibrary\steamapps\common\Unknown\game.exe",false,""),"Unknown Steam game in windowed mode");
Check(GameDetectionRules.LooksLikeGame(@"D:\Jeux\Unknown\game.exe",false,""),"Custom games folder");
Check(!GameDetectionRules.LooksLikeGame(@"D:\Portable\unknown_indie.exe",false,""),"Unclassified windowed executable uses candidate fallback");
Check(GameDetectionRules.IsIgnored("Discord",""),"Discord is ignored as foreground game");
Check(GameDetectionRules.IsIgnored("chrome",""),"Fullscreen browser is excluded");
Check(GameDetectionRules.IsIgnored("unknown",@"C:\Windows\System32\unknown.exe"),"Windows system app exclusion");
Check(GameDetectionRules.FilePrefix("Counter-Strike 2")=="Counter-Strike 2_","Human-readable replay name");
Check(GameDetectionRules.FilePrefix("A:B/C\\D?")=="A_B_C_D_","Windows filename sanitization");
Check(GameDetectionRules.FilePrefix(null)=="","No game label fallback");
Check(GameDetectionRules.FilePrefix(new string('x',100)).Length==65,"Game name length limit");
Check(GameDetectionRules.TrackNames(true,["Discord","Spotify"]).SequenceEqual(new[]{"Jeu (auto)","Discord","Spotify"}),"Automatic game slot and two manual apps");
Check(GameDetectionRules.TrackNames(true,["A","B","C"]).SequenceEqual(new[]{"Jeu (auto)","A","B"}),"Automatic slot capacity");
Check(GameDetectionRules.TrackNames(false,["A","B","C"]).SequenceEqual(new[]{"A","B","C"}),"Manual profile preserved");
Console.WriteLine("Game detection rule tests passed.");
