## ESALT Core — Stability Hotfix

- Récupération automatique de la capture après DXGI_ERROR_ACCESS_LOST (0x887A0026) et autres erreurs DXGI récupérables.
- Reconstruction de la session DXGI/D3D11/NVENC sur la même sortie, avec nouvelles tentatives pendant environ 20 secondes.
- Nouveau tampon vidéo compatible avec la résolution et les paramètres de la session rétablie ; l'ancien historique vidéo est perdu.
- Conservation des workers audio et multipistes avec recalage temporel de la nouvelle session.
- Sauvegarde désactivée pendant la récupération, statut visible dans ESALT Clip.
- Tests automatiques de classification des erreurs récupérables.

ESALT Core reste expérimental et optionnel. FFmpeg reste disponible. La récupération réelle après changement de mode vidéo et le multipiste doivent encore être validés sur matériel. Une perte persistante de capture peut toujours interrompre le replay.
