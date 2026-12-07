using ClipForge.Editor;
using ClipForge.Helpers;
using System.Diagnostics;
using System.Text.Json;

static void Require(bool pass, string message)
{
    if (!pass) throw new Exception("FAIL: " + message);
    Console.WriteLine("PASS: " + message);
}
static async Task<string> Run(string command, params string[] arguments)
{
    var info = new ProcessStartInfo(command) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
    foreach (var arg in arguments) info.ArgumentList.Add(arg);
    using var p = Process.Start(info)!;
    var stdout = p.StandardOutput.ReadToEndAsync();
    var stderr = p.StandardError.ReadToEndAsync();
    await p.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(2));
    if (p.ExitCode != 0) throw new Exception(await stderr);
    return await stdout;
}
string longOutput = string.Concat(Enumerable.Range(0,10000).Select(i => (char)('a'+i%26)));
using(var prefixReader = new StringReader(longOutput))
{
    var prefix = await BoundedToolOutput.ReadAsync(prefixReader, 123, false);
    Require(prefix.Truncated && prefix.Text == longOutput[..123] && prefixReader.Peek() == -1,"bounded prefix drains entire pipe");
}
using(var tailReader = new StringReader(longOutput))
{
    var tail = await BoundedToolOutput.ReadAsync(tailReader, 127, true);
    Require(tail.Truncated && tail.Text == longOutput[^127..] && tailReader.Peek() == -1,"bounded tail preserves final error");
}
using(var exactReader = new StringReader("12345678"))
{
    var exact = await BoundedToolOutput.ReadAsync(exactReader, 8, true);
    Require(!exact.Truncated && exact.Text == "12345678","exact limit preserved");
}
using (var raw = new MemoryStream())
using (var extra = new MemoryStream())
{
    using (var w=new BinaryWriter(raw,System.Text.Encoding.UTF8,true))
        for(int i=0;i<12;i++){w.Write(i*.01f);w.Write(i*.01f);}
    using (var w=new BinaryWriter(extra,System.Text.Encoding.UTF8,true))
        for(int i=0;i<2;i++){w.Write(.2f);w.Write(.2f);}
    var mix=new MontagePcmMixer([new(0,4/48000.0),new(8/48000.0,12/48000.0)],[new(raw,()=>1f)],[new(extra,4,()=>1f)],0);
    float[] buffer=new float[16];mix.Read(buffer);
    Require(Math.Abs(buffer[6]-.03f)<.001f&&Math.Abs(buffer[8]-.28f)<.001f&&Math.Abs(buffer[10]-.29f)<.001f&&Math.Abs(buffer[12]-.10f)<.001f,"live audio skips cut and places sound at the correct frame");
    var seek=new MontagePcmMixer([new(0,4/48000.0),new(8/48000.0,12/48000.0)],[new(raw,()=>.5f)],[],5/48000.0);
    seek.Read(buffer.AsSpan(0,4));
    Require(Math.Abs(buffer[0]-.045f)<.001f&&Math.Abs(buffer[2]-.05f)<.001f,"live seek after cut");
}
var boundedUndo = new MontageEdit(10);
Require(boundedUndo.AddSound("old.wav",1),"initial undo asset");
boundedUndo.RemoveSound(0);
Require(boundedUndo.ReferencedSoundFiles().Contains("old.wav"),"removed asset retained for Undo");
Require(boundedUndo.AddSound("current.wav",1),"current undo asset");
for(int i=0;i<MontageEdit.MaxUndo+4;i++)
    Require(boundedUndo.SetSound(0,1,i%2==0?.5:.8),"edit accepted");
Require(!boundedUndo.ReferencedSoundFiles().Contains("old.wav"),"obsolete asset released after undo eviction");
int undoCount=0;
while(boundedUndo.CanUndo){boundedUndo.Undo();undoCount++;}
Require(undoCount==MontageEdit.MaxUndo,"bounded undo history");
var trim = new MontageEdit(10);
Require(trim.Split(4) && trim.AddSound("music.wav", 8), "trim fixture");
Require(trim.Trim(0,true,1) && Math.Abs(trim.Duration-9)<.001 && Math.Abs(trim.SourceTime(0)-1)<.001 && Math.Abs(trim.Sounds[0].Start-7)<.001,"left ripple trim and sound alignment");
Require(trim.Trim(1,false,2) && Math.Abs(trim.Duration-7)<.001,"right ripple trim");
trim.Undo(); Require(Math.Abs(trim.Duration-9)<.001,"trim undo");
Require(!trim.Trim(0,true,3) && !trim.Trim(0,false,-1),"invalid trim rejected");
var edit = new MontageEdit(6);
Require(edit.Split(2) && edit.Split(4), "two precise splits");
Require(edit.AddSound("sound.wav", 5), "sound placed on output timeline");
Require(edit.Remove(1) && Math.Abs(edit.Duration - 4) < .001 && Math.Abs(edit.SourceTime(2.5) - 4.5) < .001, "remove middle segment and remap playhead");
Require(Math.Abs(edit.Sounds[0].Start - 3) < .001, "sound shifts after cut");
edit.Undo();
Require(edit.Duration == 6 && edit.Parts.Count == 3 && edit.Sounds[0].Start == 5, "undo restores edit and sound position");
Require(!edit.Split(0) && !edit.Split(6), "reject boundary splits");
edit.Remove(1);
Require(edit.SetSound(0, 1.25, .6), "sound position and gain");
var root = Path.Combine(Path.GetTempPath(), "esalt-montage-test-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    string source = Path.Combine(root, "source with spaces.mp4"), pcm = Path.Combine(root, "track.pcm"), sound = Path.Combine(root, "sound.wav"), result = Path.Combine(root, "result.mp4");
    await Run("ffmpeg", "-v","error","-y","-f","lavfi","-i","testsrc2=size=320x180:rate=30:duration=6","-c:v","libx264","-pix_fmt","yuv420p",source);
    await Run("ffmpeg", "-v","error","-y","-f","lavfi","-i","sine=frequency=440:sample_rate=48000:duration=6","-ac","2","-c:a","pcm_f32le","-f","f32le",pcm);
    await Run("ffmpeg", "-v","error","-y","-f","lavfi","-i","sine=frequency=880:sample_rate=48000:duration=1","-c:a","pcm_s16le",sound);
    edit.RemoveSound(0);
    edit.AddSound(sound,1.25); edit.SetSound(0,1.25,.6);
    await Run("ffmpeg", MontageRender.Build(source, [new(pcm,.5)], edit.Parts, edit.Sounds, result).ToArray());
    using var json = JsonDocument.Parse(await Run("ffprobe","-v","error","-show_streams","-show_format","-of","json",result));
    var streams = json.RootElement.GetProperty("streams").EnumerateArray().ToArray();
    Require(streams.Any(s=>s.GetProperty("codec_type").GetString()=="video") && streams.Any(s=>s.GetProperty("codec_type").GetString()=="audio"), "real MP4 contains video and mixed audio");
    double duration = double.Parse(json.RootElement.GetProperty("format").GetProperty("duration").GetString()!, System.Globalization.CultureInfo.InvariantCulture);
    Require(Math.Abs(duration-4)<.15,"exported duration reflects cut");
    string rawResult=Path.Combine(root,"raw-result.mp4");
    await Run("ffmpeg",MontageRender.Build(source,[new(pcm,.5)],edit.Parts,[new(pcm,1,.25,true)],rawResult).ToArray());
    Require(new FileInfo(rawResult).Length>0,"export of decoded PCM sound");
    string silent=Path.Combine(root,"silent.mp4");
    await Run("ffmpeg", MontageRender.Build(source, [], [new(0,2)], [], silent, true).ToArray());
    Require(new FileInfo(silent).Length>0,"preview works with silent input");
    Require(File.Exists(source)&&File.Exists(pcm)&&File.Exists(sound),"original files intact");
}
finally { Directory.Delete(root,true); }
Console.WriteLine("ALL MONTAGE TESTS PASSED");
