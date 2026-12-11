## Adaptive Replay Buffer
- Tampon vidéo ESALT Core adaptatif : agrandissement à la demande sans vider le replay.
- Modes automatique, économie (128 Mio) et personnalisé (128–2048 Mio).
- Replay natif de 5 à 300 secondes et 30/60/120/144 FPS.
- Benchmark : capacité réellement allouée, limite et durée calculée selon la fréquence de capture.
- Tests de conservation du contenu, croissance, limite mémoire, éviction et télémétrie.

La limite concerne le tampon vidéo compressé uniquement. Les clips peuvent être plus courts si la limite est atteinte ; les fréquences élevées et les longues sauvegardes restent à valider sur matériel NVIDIA.