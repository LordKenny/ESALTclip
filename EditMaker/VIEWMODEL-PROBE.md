# Viewmodel Drop — local feasibility gate

Only run in a locally loaded CS2 demo with -insecure, never during matchmaking.
No injection or third-party game hooks. The following candidate cvars are listed by public CS2 command dumps but have NOT been tested by ESALT:
`r_drawviewmodel`, `r_drawblankworld`, `r_drawcsplayers`, `r_drawskybox`.
Reference: https://cs2.poggu.me/dumped-data/convar-list/

1. Select the intended POV, pause at a known tick and verify it using the existing demo controls.
2. In console query each cvar without a value and record the original values and permission/errors. Hide console/UI before each screenshot.
3. Save a full-quality PNG of the normal frame. Try r_drawblankworld true and check whether hands/weapon remain visible. If required test r_drawcsplayers false and r_drawskybox false separately. Record results; do not assume any command works.
4. Restore the original world cvars. Without moving the tick, try r_drawviewmodel false and capture another PNG. Restore r_drawviewmodel to its original value.
5. Capture a second normal frame for measuring temporal instability; check tick, player and resolution again.
6. If the two normal captures differ substantially, do not claim clean alpha. Differences of normal/hidden screenshots only estimate a mask, not true alpha. Test on multiple skins and maps; save evidence.
7. Restore all original values and exit the offline session.

## Transition intégrée (expérimentale, références manuelles)
Dans Edit Maker, sélectionne les actions, la musique et la durée. Choisis le numéro du raccord et clique sur Afficher / copier le tick à capturer. Note le Steam ID et le round. Dans la démo hors ligne, sélectionne ce joueur, place-toi au tick et mets en pause. Applique le protocole ci-dessus. Les deux PNG doivent être des images de la zone vidéo CS2 exacte, sans curseur, console, bordure ni overlay et à la résolution de la capture en cache. Ferme CS2 avant l'export. Reviens dans Edit Maker avec les mêmes actions et paramètres, importe les PNG, puis exporte. Un contrôle de différence rejette les paires vides ou trop instables ; un contrôle approximatif compare la référence au gameplay décodé. Le shader efface progressivement le monde, anime les pixels isolés en chute/rotation et raccorde au clip suivant. La musique continue et l'audio gameplay diminue pendant la chute. La transition est une couche 2D figée, pas une arme 3D reconstruite. Les commandes de CS2 et le POV restent à confirmer localement. Un seul raccord par export pour ce MVP.
