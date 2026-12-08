## ESALT Core Preview

- Nouveau moteur expérimental de capture DXGI/D3D11 et NVENC direct, sans processus FFmpeg pour le replay natif.
- Buffer vidéo compressé circulaire, audio WASAPI et export H.264/AAC MP4.
- Activation dans Paramètres > Replay > Utiliser ESALT Core (expérimental NVIDIA).
- FFmpeg reste le moteur par défaut, avec retour automatique vers FFmpeg si le démarrage natif échoue.
- Profil expérimental : sortie DXGI 0, NVIDIA/Auto, 60 FPS, 5 à 60 secondes, AAC stéréo 128 kb/s ; pas de curseur ni pistes par application. Une erreur en cours de capture arrête le replay avec un message, sans changement silencieux de source.
- Les binaires natifs sont inclus dans le ZIP et le setup. Montage et enregistrement manuel restent inchangés.

La compilation et les tests automatisés sont validés avant publication. Le prototype vidéo/audio a été testé sur RTX 3050, mais l'intégration complète dans l'application, les performances, la sauvegarde en cours de capture et la stabilité prolongée restent à tester. Aucun gain GPU garanti.
