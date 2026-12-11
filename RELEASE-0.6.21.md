## Native Replay Restore

- Conservation du profil de replay actif avant une session Highlights.
- Redémarrage automatique du replay après fermeture de CS2, restauration du profil de démo et arrêt de la capture Highlights.
- Si ESALT Core était actif, tentative de restauration native avec une seconde tentative en cas d'échec, sans basculement automatique vers FFmpeg.
- Désactivation des commandes de capture normales durant la session Highlights.
- En cas d'échec, indication explicite dans Capture plutôt qu'un changement silencieux de moteur.

FFmpeg reste utilisé pour le Highlight Maker et, selon les paramètres, pour l'assemblage audio multipiste. Le redémarrage natif reste à vérifier avec un vrai GPU NVIDIA et CS2.