## ESALT Core Benchmark

- Nouveau benchmark dans Paramètres > Développeur, sur le replay ESALT Core actif.
- Tests de 15, 30 ou 60 secondes avec compte à rebours pour retourner en jeu.
- Mesures CPU, RAM, mémoire privée, cadence encodée, durée des appels NVENC, images en retard et rejetées, récupération DXGI, tampon.
- Test facultatif de sauvegarde temporaire avec mesure du temps d'export.
- Rapports locaux TXT, JSON, CSV et copie du résumé.
- Télémétrie C++ et tests automatiques de validation des compteurs.

- Compteurs GPU Windows par processus, moteur le plus occupé et VideoEncode, si disponibles.
- Optimisation des copies PCM et de l'assemblage audio par blocs.

Pas de mesure des FPS du jeu ni de l'utilisation totale du GPU. Les résultats matériels restent à valider sur une vraie session NVIDIA.
- CI : cache NuGet/Go et suppression des exécutions redondantes sur les branches release ; les tests bloquants sont conservés.

- Optimisation du snapshot vidéo compressé : copie compacte par blocs et réduction du temps passé sous le verrou vidéo pendant l'export.
- Moyennes pondérées et métadonnées du profil de capture dans les rapports JSON.
