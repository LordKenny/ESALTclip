# ESALT Highlights prototype

CS2 Source 2 DEM import, local parser process (demoinfocs v5.3.0). Lists human players by their in-demo names and uses stable SteamID64 for filtering. Groups enemy kills by player and round, lists 2K+ actions, headshots, demo tick, frame and time bounds. No video rendering, clutch classification, FACEIT API or compressed demo extraction yet. Public Steam XML profile photos are optional, current rather than historical, and may be unavailable; initials are the fallback. No demo upload. Test coverage currently synthetic grouping only; real demos need validation.
