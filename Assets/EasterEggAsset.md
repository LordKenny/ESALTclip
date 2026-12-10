# Optional hidden audio asset

Place the supplied audio file here as `easteregg.wav` (PCM WAV recommended) or `easteregg.ogg`. The project includes either asset in build and publish output when present. A PCM WAV plays directly in WPF. OGG uses the installed FFmpeg decoder only when triggered. The same filenames can also be placed in `%LOCALAPPDATA%\ClipForge` to test without rebuilding; local assets take priority. No bundled sound is present until the file is added.
