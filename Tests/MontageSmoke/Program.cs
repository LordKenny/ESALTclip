using ClipForge.Editor;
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
    string silent=Path.Combine(root,"silent.mp4");
    await Run("ffmpeg", MontageRender.Build(source, [], [new(0,2)], [], silent, true).ToArray());
    Require(new FileInfo(silent).Length>0,"preview works with silent input");
    Require(File.Exists(source)&&File.Exists(pcm)&&File.Exists(sound),"original files intact");
}
finally { Directory.Delete(root,true); }
Console.WriteLine("ALL MONTAGE TESTS PASSED");
