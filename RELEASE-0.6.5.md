## Memory Optimization

- Libération du lecteur vidéo natif et de l’éditeur vide lorsqu’ils ne sont plus utilisés.
- Miniatures et formes d’onde : caches réduits, libération en arrière-plan et annulation des calculs obsolètes.
- Buffers audio dimensionnés à deux secondes ; politique de réserve et de récupération conservée.
- Limitation des threads du montage logiciel et de l’extraction audio.
- Historique de montage limité à 128 annulations et nettoyage des ressources qui ne sont plus accessibles.
- Chargement à la demande des listes de paramètres et du lecteur de notifications.
- Réutilisation du tampon CS2 et sorties des outils multimédias plafonnées.
- Mesures CPU/RAM incluant les processus FFmpeg, export CSV et tests de régression.

Les profils de capture NVIDIA, AMD et Intel, la cadence et la qualité demandées ne sont pas modifiés. Les exports peuvent être plus longs. Les gains de RAM en replay réel sous Windows et la compatibilité matérielle restent à mesurer. Voir PERFORMANCE.md pour le protocole de mesure.

Installateur Windows x64 et ZIP portable, avec sommes SHA-256. FFmpeg/ffprobe requis, non inclus. Installateur non signé.
