# Steam Replay Fix & Obsidian UI

- Preserve the original HTTP/HTTPS Valve replay URL; forcing HTTPS on HTTP replay servers could prevent downloads. No Steam cookies or credentials are sent to replay servers. Strict host/path validation and restricted redirects.
- Native dark match cards use ESALT's own theme resources, with player kills, highlight count, date and clear errors. Copy an error directly; failures no longer disappear behind a generic result summary.
- Validate compressed replay signatures and file lengths, show HTTP/decompression/timeout details, reuse downloaded demos from a local cache, and log failures locally.
- Regression checks for accepted Valve URLs, cache keys and redirect restrictions. Live Valve servers and WPF appearance still require validation on a real PC. HTTP replay content is not encrypted in transit.
