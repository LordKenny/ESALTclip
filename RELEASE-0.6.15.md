## Automatic Highlights Preview

- Correction de l'option FFmpeg thread_queue_size incompatible avec certaines versions.
- Analyse individuelle des ticks de chaque kill et découpage des temps morts.
- Trois secondes avant chaque kill, deux secondes après ; fusion des séquences proches.
- Pilotage local de la démo via configuration temporaire, validation F8 et commande F9 réservée.
- Sélection du joueur par pseudo unique et contrôle des ticks de départ et de fin.
- Capture WGC de la fenêtre CS2, audio du processus et assemblage des séquences MP4.
- Conservation du profil vidéo 16:9, du lancement -insecure et du journal de restauration.

Réimporte la démo après la mise à jour. Sélectionne le joueur et le highlight, lance CS2 depuis ESALT, attends le chargement de la démo, ferme la console si ouverte et appuie sur F8 dans CS2. F9 est temporairement réservé au pilotage. Cette preview nécessite un test réel du pilotage, du format du journal CS2, du point de vue et de la synchronisation des coupes. Les tests CI ne valident pas la lecture en jeu. La génération de tous les highlights en série n'est pas encore intégrée.
