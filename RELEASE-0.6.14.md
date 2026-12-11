## Highlights Rendering Preview

- Lancement de CS2 en mode démo avec -insecure, profil vidéo temporaire en 16:9 (720p, 1080p ou 1440p).
- Sauvegarde des paramètres vidéo originaux, restauration après fermeture et récupération du profil en cas d'interruption.
- Navigation assistée par commande de console copiée.
- Export MP4 chronométré à 60 FPS avec capture WGC de la fenêtre CS2 et audio WASAPI du processus CS2 uniquement.
- Durée calculée à partir du highlight (jusqu'à 5 secondes avant, 3 après, maximum 180 secondes).
- Validation du fichier par ffprobe et ajout à la bibliothèque.
- Annulation de l'export et nettoyage des fichiers incomplets.

Preview : sélectionner le point de vue, positionner et reprendre la démo manuellement. Le rendu automatique en série et la navigation automatique ne sont pas encore intégrés. FFmpeg compatible gfxcapture et ffprobe sont requis. Le profil de lancement, la résolution effective, la restauration et la synchronisation audio/vidéo restent à valider sur une installation CS2 réelle.
