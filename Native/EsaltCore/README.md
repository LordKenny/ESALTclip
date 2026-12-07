# ESALT Core — phase 1
Experimental Windows x64 DXGI/D3D11 capture library. No FFmpeg dependency for capture.
One session per selected adapter/output, used by one thread. The acquired desktop resource is released on every successful acquisition. A persistent GPU texture is reused for desktop updates, with no CPU readback. Cursor-only events skip the copy; cursor rendering is not implemented. Polling is event-driven, not a 60 FPS encoder. On access loss destroy and recreate the session; HRESULTs are returned to the caller.
Build: cmake -S Native/EsaltCore -B native-build -A x64 ; cmake --build native-build --config Release.
ABI smoke test: ctest --test-dir native-build -C Release. Interactive capture smoke executable requires an active desktop and measures acquisition/update counts for 10 seconds. Hosted CI validates compilation and ABI, not desktop capture.
Next: GPU texture handoff, pacing and rotation, NVENC integration, audio synchronization, replay muxing, safe fallback. The production WPF app still uses FFmpeg; this prototype does not record clips or claim a GPU performance improvement.
