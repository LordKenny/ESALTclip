# Viewmodel Drop — local feasibility gate

Only run in a locally loaded CS2 demo with -insecure, never during matchmaking.
No injection or third-party game hooks. The following candidate cvars are listed by public CS2 command dumps but have NOT been tested by ESALT:
`r_drawviewmodel`, `r_drawblankworld`, `r_drawcsplayers`, `r_drawskybox`.
Reference: https://cs2.poggu.me/dumped-data/convar-list/

1. Select the intended POV, pause at a known tick and verify it using the existing demo controls.
2. In console query each cvar without a value and record the original values and permission/errors. Hide console/UI before each screenshot.
3. Save a full-quality PNG of the normal frame. Try r_drawblankworld true and check whether hands/weapon remain visible. If required test r_drawcsplayers false and r_drawskybox false separately. Record results; do not assume any command works.
4. Restore the original world cvars. Without moving the tick, try r_drawviewmodel false and capture another PNG. Restore r_drawviewmodel to its original value.
5. Capture a second normal frame for measuring temporal instability; check tick, player and resolution again.
6. If the two normal captures differ substantially, do not claim clean alpha. Differences of normal/hidden screenshots only estimate a mask, not true alpha. Test on multiple skins and maps; save evidence.
7. Restore all original values and exit the offline session.

Native capture gate: the current Highlights/DemoClipExporter uses external FFmpeg WGC and process PCM; DemoHighlightMontage assembles with libx264. Native/EsaltCore is desktop-oriented and its existing encoder API is not an offline arbitrary-texture compositor. Implement and validate a native CS2 window capture and texture-input encoder before enabling actual Edit Maker generation. The prototype only exports a JSON plan. POV confirmation is not currently exposed by the console controller; do not label it verified.
