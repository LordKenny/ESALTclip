using System.Diagnostics;
using System.IO;
using ClipForge.Helpers;

namespace ClipForge.Capture;

internal sealed record EncoderProfile(string Codec, string Name, bool Direct, string? Filter, bool SafeMode = false)
{
    public bool IsSoftware => Codec == "libx264";
    public string Description => Name + (Direct ? " · GPU direct" : IsSoftware ? " · CPU" : " · transfert mémoire") + (SafeMode ? " · compatibilité 720p/30 FPS max" : "");
    public int EffectiveFps(int requested) => SafeMode ? Math.Min(requested,30) : requested;

    public IEnumerable<string> Arguments(int fps, int quality, bool replay, CaptureTarget target)
    {
        quality = Math.Clamp(quality, 15, 35);
        var args = new List<string>();
        if ((target.Gpu || target.SoftwareDesktop) && Filter is not null) args.AddRange(["-vf", Filter]);
        args.AddRange(["-c:v", Codec]);
        switch (Codec)
        {
            case "h264_nvenc":
                // Preserve the proven NVIDIA fast replay path.
                bool lowLatency = replay || !target.Gpu;
                args.AddRange(["-preset", lowLatency ? "p1" : "p4", "-tune", lowLatency ? "ll" : "hq",
                    "-rc", "vbr", "-cq", quality.ToString(), "-b:v", "0"]);
                if (!target.Gpu) args.AddRange(["-bf", "0"]);
                break;
            case "h264_amf":
                args.AddRange(["-quality", "speed", "-usage", "lowlatency", "-rc", "cqp",
                    "-qp_i", quality.ToString(), "-qp_p", quality.ToString(), "-bf", "0"]);
                break;
            case "h264_qsv":
                args.AddRange(["-preset", "veryfast", "-global_quality", quality.ToString(), "-bf", "0"]);
                break;
            case "libx264":
                args.AddRange(["-preset", "ultrafast", "-tune", "zerolatency", "-crf", quality.ToString(), "-bf", "0"]);
                if(SafeMode)args.AddRange(["-threads:v","2"]);
                break;
            default:
                throw new InvalidOperationException("Encodeur inconnu.");
        }
        if (!target.Gpu)
            args.AddRange(["-r", fps.ToString(), "-fps_mode", "cfr"]);
        if (replay)
        {
            if (target.Gpu) args.AddRange(["-r", fps.ToString()]);
            args.AddRange(["-g", (fps * 2).ToString(),
                "-force_key_frames", "expr:gte(t,n_forced*2)"]);
        }
        return args;
    }
}

internal static class VideoEncoder
{
    public static string Normalize(string? preference) => preference is "nvenc" or "amf" or "amf-safe" or "qsv" or "cpu" ? preference : "auto";

    private static IEnumerable<EncoderProfile> Candidates(string preference, string resolution, CaptureTarget target)
    {
        // The compatibility path is opt-in. The selected source is preserved.
        if(Normalize(preference)=="amf-safe" || target.SoftwareDesktop)
        {
            // Software scaling is deliberate: old Vega/D3D11 drivers may reject
            // GPU conversion. Never upscale; preserve aspect ratio and even sizes.
            string transfer=target.SoftwareDesktop?"":"hwdownload,format=bgra,";
            string scale=transfer+"scale=w='min(iw,1280)':h='min(ih,720)':force_original_aspect_ratio=decrease:force_divisible_by=2";
            var safe=new EncoderProfile[]{
                new("h264_amf","AMD AMF",false,scale+",format=nv12",true),
                new("libx264","x264 secours",false,scale+",format=yuv420p",true)
            };
            // GDI is deliberately a compatibility-only source. Explicit choices
            // other than AMF / CPU stay explicit rather than silently switching.
            if(target.SoftwareDesktop && Normalize(preference) is "nvenc" or "qsv")
                throw new InvalidOperationException("Pour l’écran GDI, sélectionne AMD compatibilité, AMD AMF ou CPU.");
            return Normalize(preference) switch {
                "cpu"=>safe.Where(p=>p.IsSoftware),
                "amf"=>safe.Where(p=>!p.IsSoftware),
                _=>safe
            };
        }
        // Keep the verified native WGC path; no D3D11 conversion for WGC.
        bool native = !target.Gpu || resolution is not ("720" or "1080" or "1440");
        // Both Desktop Duplication and WGC produce D3D11 hardware frames.
        string download = "hwdownload,format=bgra" +
            (native ? ",pad=ceil(iw/2)*2:ceil(ih/2)*2" : $",scale=-2:{resolution}");
        string? gpuScale = native ? null : $"scale_d3d11=w=-2:h={resolution}:format=nv12";
        EncoderProfile[] profiles =
        [
            new("h264_nvenc", "NVIDIA NVENC", true, gpuScale),
            new("h264_amf", "AMD AMF", true, gpuScale),
            new("h264_nvenc", "NVIDIA NVENC", false, download + ",format=nv12"),
            new("h264_amf", "AMD AMF", false, download + ",format=nv12"),
            new("h264_qsv", "Intel Quick Sync", false, download + ",format=nv12"),
            new("libx264", "x264", false, download + ",format=yuv420p")
        ];
        string? codec = Normalize(preference) switch
        {
            "nvenc" => "h264_nvenc", "amf" => "h264_amf", "qsv" => "h264_qsv", "cpu" => "libx264", _ => null
        };
        return profiles.Where(p => codec is null || p.Codec == codec);
    }

    public static async Task<EncoderProfile> SelectAsync(string preference, int fps, string resolution, int quality, bool replay, CaptureTarget target)
    {
        string ffmpeg = FFmpegLocator.Find("ffmpeg.exe");
        // When NVENC is explicitly requested, use the exact verified WGC path.
        // The replay startup checks completed segments and reports actual FFmpeg errors.
        if (!target.Gpu && replay && Normalize(preference) == "nvenc")
        {
            CaptureDiagnostics.Write("Explicit WGC NVENC: direct path, no intermediate conversion or silent fallback.");
            return new EncoderProfile("h264_nvenc", "NVIDIA NVENC", true, null);
        }
        var failures = new List<string>();
        foreach (var profile in Candidates(preference, resolution, target))
        {
            int effective=profile.EffectiveFps(fps);
            bool sustained=profile.Codec=="h264_amf"||profile.SafeMode;
            int frames=sustained?effective*3:8;
            var args = new List<string>
            {
                "-hide_banner", "-nostdin", "-loglevel", "error", "-abort_on", "empty_output",
                
            };
            args.AddRange(target.Arguments(effective));
            args.AddRange(target.VideoMappingArguments(effective, profile.Filter));
            args.AddRange(profile.Arguments(effective, quality, replay, target));
            if(sustained)args.AddRange(["-nostats","-progress","pipe:1"]);
            args.AddRange(["-an", "-frames:v", frames.ToString(), "-f", "null", "-"]);
            string? error = await ProbeAsync(ffmpeg, args, sustained?frames:0);
            if (error is null) return profile;
            failures.Add($"{profile.Description} : {error}");
            Debug.WriteLine(failures[^1]);
        }
        throw new InvalidOperationException("Aucun encodeur utilisable. Vérifie FFmpeg, les pilotes et l’écran actif.\n" + string.Join("\n", failures));
    }

    private static async Task<string?> ProbeAsync(string ffmpeg, IEnumerable<string> args,int expectedFrames)
    {
        var info = new ProcessStartInfo
        {
            FileName = ffmpeg, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardError = true, RedirectStandardOutput = true
        };
        foreach (string arg in args) info.ArgumentList.Add(arg);
        CaptureDiagnostics.Command("Encoder probe", info);
        var elapsed=Stopwatch.StartNew();
        using var process = Process.Start(info) ?? throw new InvalidOperationException("FFmpeg ne démarre pas.");
        var stderr = BoundedToolOutput.ReadAsync(process.StandardError,8192,keepTail:true);
        var stdout = BoundedToolOutput.ReadAsync(process.StandardOutput,65536,keepTail:true);
        try
        {
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
        }
        catch (TimeoutException)
        {
            if (!process.HasExited) process.Kill(true);
            await process.WaitForExitAsync();
            await Task.WhenAll(stderr, stdout);
            return "délai de test dépassé";
        }
        string error = (await stderr).Text.Trim();
        string progress=(await stdout).Text;
        CaptureDiagnostics.Write($"Probe exit={process.ExitCode}; elapsed={elapsed.Elapsed.TotalSeconds:0.00}s; {error}");
        if (process.ExitCode == 0)
        {
            if(expectedFrames>0)
            {
                var report=AmdReplayHealth.CheckProbe(progress,expectedFrames,elapsed.Elapsed.TotalSeconds);
                CaptureDiagnostics.Write("Sustained probe: "+(report??"PASS"));
                return report;
            }
            return null;
        }
        return error.Length == 0 ? $"code {process.ExitCode}" : error.Length > 500 ? error[..500] : error;
    }
}
