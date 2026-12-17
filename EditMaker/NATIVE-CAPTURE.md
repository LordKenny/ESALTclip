# Experimental native capture queue
1. Install the complete branch build with NativeCore/EsaltEditCapture.exe.
2. Import a local CS2 demo, open Edit Maker, select a player or all players and prepare the capture queue. Music is not required for this step.
3. Launch the existing offline -insecure Highlights session at 1080p (or a supported 16:9 size). Hide the console and demo UI. Press F8 once in CS2.
4. The queue seeks each segment using the existing controller and preserves the native killfeed. WGC captures the CS2 HWND only, cursor disabled. The worker uses the existing Nvenc implementation, process audio and Media Foundation MP4/AAC writer. No FFmpeg fallback.
5. The Stop capture button cancels at any point; F8 retries missing segments. A completed segment is kept under LocalAppData/ClipForge/EditCaptureCache using demo SHA-256, player, ticks, resolution and engine version. After an application crash, re-import the same demo and prepare the same actions to reuse completed captures. No automatic job restoration yet.
6. POV selection is requested, not verified by the game controller. Observe the actual POV on each segment. Cache metadata explicitly marks POV unverified. Timing between demo_resume and worker START is approximate; compare first/last shots and audio on local hardware. Native capture is experimental, not ready for a public release.
7. Captures are source segments, not yet individually assembled highlights or a music montage. The JSON timeline export remains independent.

Preview 2: readiness is based on the process audio client successfully starting, not on audio packets before demo_resume. Silent missing tail is zero-filled, logged, and never replaced with desktop audio. If F8 does not advance, inspect the new diagnostic stages in %LOCALAPPDATA%/ClipForge/Diagnostics/capture.log.

Preview 3: the WGC pool keeps the full window size. The worker measures the CS2 client area in physical pixels and copies only that region to the NVENC texture. Already client-sized frames pass through unchanged. If borders are present, the WGC size must match the DWM visible frame or the Win32 window rectangle. There is no guessed offset or rescaling. The log shows the measured sizes, crop origin and output. READY and the MP4 use the client dimensions, which must still match the selected profile before demo_resume.
