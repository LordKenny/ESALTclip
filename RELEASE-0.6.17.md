## Highlights Capture Recovery

- Séparation de la capture vidéo WGC/NVENC et du son exclusif de CS2.
- Enregistrement intermédiaire MPEG-TS et PCM, sans multiplexage MP4 ni entrée audio pipe pendant la capture.
- Arrêt explicite du processus vidéo et récupération du segment si les images et le son sont complets malgré un crash à la fermeture.
- Nouvelle tentative automatique du segment avec encodeur CPU si la vidéo est incomplète.
- Assemblage MP4 hors ligne avec coupes indépendantes audio/vidéo.
- Conservation des séquences validées et de leur manifeste en cas d'échec ultérieur.
- Diagnostics du code de sortie Windows et tests de validation des médias incomplets.

Le log de la 0.6.16 confirme un crash FFmpeg 0xC0000005 après le premier segment, mais pas sa cause interne. Ce correctif isole le multiplexage et l'audio de la capture vidéo ; il reste à confirmer sur une vraie session CS2. Aucun highlight incomplet n'est publié comme complet.