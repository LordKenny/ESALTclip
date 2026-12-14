# Native Match Highlights

- ESALT-native match table using replay links from the signed-in Steam history page.
- Steam login and synchronization use the existing WebView2 session; native table replaces the history webpage after sync.
- Analyze one or up to three unprocessed demos at a time; show real player kills and highlight group counts, select another player, open the selected demo in the Highlight Maker without reparsing.
- Unknown statistics stay blank until analyzed. Only visible history pages with supported replay links are listed; expired or unavailable demos may not be present. Statistics and downloaded paths are retained for the open match window, not a persistent match index. Steam HTML changes and live login/replay URLs require real-world testing.
