## ESALT Core — Native Multitrack

- Capture audio native par application, jusqu'à trois pistes de processus et une piste microphone.
- Détection automatique du jeu et sélection des applications existantes.
- Buffers PCM indépendants, synchronisés avec le replay vidéo.
- MP4 principal avec mix stéréo et fichier .tracks.m4a compatible avec l'éditeur existant.
- Aucun processus FFmpeg pendant la capture native ; FFmpeg reste requis pour assembler les pistes AAC à la sauvegarde.
- Activation via Paramètres > Replay > ESALT Core, puis option de séparation des pistes audio existante.
- Configuration native expérimentale : NVIDIA/DXGI, 60 FPS, 5–60 secondes, Windows build 20348 ou plus récent pour le multipiste. FFmpeg reste le moteur par défaut.

Compilation et tests automatisés requis avant publication. Le multipiste réel, l'isolation des applications, la synchronisation, les performances et la stabilité restent à valider sur matériel. Une application absente ou une activation audio échouée peut produire une piste silencieuse ; consulter les diagnostics.
