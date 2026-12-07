namespace ClipForge.Capture;

internal sealed record EncoderProfile(string Codec, string Name, bool Direct, string? Filter, bool SafeMode = false, bool CompactReplay = false)
{
    public bool IsSoftware => Codec == "libx264";
    public string Description => Name + (Direct ? " · GPU direct" : IsSoftware ? " · CPU" : " · transfert mémoire") + (CompactReplay ? " · 4 surfaces" : "") + (SafeMode ? " · compatibilité 720p/30 FPS max" : "");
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
                // Only the measured native DXGI replay path, never other codecs or manual recording.
                if (CompactReplay && replay && Direct && target.Gpu && Filter is null && fps == 60)
                    args.AddRange(["-surfaces", "4"]);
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
