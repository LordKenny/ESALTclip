# Performance / mémoire — branche de développement

Base : release 0.6.4. Pas de modification des profils NVENC/AMF/QSV en temps réel, du FPS demandé ni de la qualité demandée. Pas de GC forcé, de TrimWorkingSet ou de limite globale artificielle.

## Changements

- Libération du décodeur vidéo lorsque le studio est masqué, reconstruction de la prévisualisation à la position précédente. Le montage et ses fichiers restent disponibles.
- Destruction du studio vide lorsque la page est quittée ; le studio est recréé à la demande.
- Miniatures : 24 entrées maximum, libération à la fermeture de la page, annulation et garde de génération contre les travaux obsolètes.
- Formes d'onde : une génération simultanée maximum, annulation lors du masquage, éviction des pistes retirées, libération du cache.
- Historique : 128 opérations annulables, nettoyage des sons importés devenus inaccessibles via l'historique (jamais des originaux).
- Audio : FIFO 2 secondes au lieu de 5, réserve 100 ms et seuil de délestage 500 ms conservés. Une piste stéréo 48 kHz float32 réserve environ 0,73 Mio plutôt que 1,83 Mio ; économie théorique 1,10 Mio/piste.
- Montage logiciel : 2 threads de décodage vidéo et 2 d'encodage ; décodage/extraction audio limité à 1 thread. Sortie H.264, preset et CRF inchangés. Le temps d'export peut augmenter.
- Configuration : énumérations des applications, fenêtres et moteurs vocaux à la première ouverture des paramètres ; paramètres sauvegardés conservés.
- Notifications : fermeture du lecteur après lecture/erreur ; récepteur CS2 réutilise un seul tampon par session.
- Sorties des outils : plafonds sur les chaînes conservées, drainage complet des pipes.
- Mesure CPU/RAM du processus et des descendants, mémoire privée, handles, p95, pics, CSV.

## Mesure expérimentale du montage

FFmpeg logiciel sous Linux, clips synthétiques testsrc2, H.264, CRF 20, preset veryfast, filtre split/trim/concat identique, threads de filtre 2. Mesure /usr/bin/time -f %M. Une exécution par configuration ; ces chiffres ne représentent pas une capture de jeu Windows.

| Cas | Threads automatiques | Décodage/encodage 2 threads | Temps auto / limité |
| --- | ---: | ---: | ---: |
| 720p30, source 12 s, 4 parties de 2 s | 252504 Kio | 187544 Kio | 1,10 / 1,05 s |
| 1080p60, source 8 s, 3 parties de 2 s | 475512 Kio | 337172 Kio | 2,51 / 3,21 s |

Les deux sorties 1080p60 ont 360 images, 1920x1080 et la même durée vidéo déclarée. Cela ne démontre ni une qualité bit-à-bit identique ni un gain RAM en replay. Le remplacement de split/concat par select/setpts a également été essayé à 720p30 : aucun gain significatif, donc il n'est pas retenu.

## Validation Windows A/B

Comparer 0.6.4 et la branche de développement, même PC, même pilote, même FFmpeg, mêmes réglages et même clip. Redémarrer ESALT entre scénarios, répéter trois fois.

Exemples dans PowerShell depuis la racine du dépôt :

    .\Measure-ESALT.ps1 -Seconds 120 -Scenario idle -CsvPath idle.csv
    .\Measure-ESALT.ps1 -Seconds 300 -Scenario replay -CsvPath replay.csv
    .\Measure-ESALT.ps1 -Seconds 600 -Scenario studio-cycles -CsvPath studio.csv

Mesurer au repos, replay 60 FPS minimisé, ouverture/fermeture du studio 20 fois, lecture de clips 1080p60/1440p60, export et compression, puis 30 minutes de replay avec sauvegardes. Contrôler App_Private_Mio, Child_Private_Mio, Total_RAM_Mio, Handles ; distinguer VRAM et mémoire système (gestionnaire de tâches / outil GPU). Vérifier que la mémoire privée ne croît pas continuellement après échauffement, que les clips sont lisibles, sans trous audio ni pertes de pistes, que les FPS et les frametimes du jeu ne régressent pas. Vérifier les montages non enregistrés, annulation et réouverture de la prévisualisation après minimisation ; tester AMD/NVIDIA/Intel avant une release.

Les seuils ne sont pas des garanties. Aucun gain RAM global Windows n'a encore été mesuré ici.


## GPU benchmark V4 — RTX 3050, 1920x1080 60 FPS, FFmpeg 9.1

Desktop idle, no audio or disk output, 45 seconds per test. Reference repetitions: 3D 5.88/5.81%, NVENC 38.42/37.73%, RAM 97.38/98.03 MiB. Four surfaces: 5.58%, 37.92%, 97.65 MiB, 2700 frames, 22 duplicates, zero drops. Small difference, not a demonstrated game FPS improvement. Eight surfaces increased RAM to 122.60 MiB. Zero latency had 535 duplicates; WGC had 2626 duplicates on static desktop. Multipass disabled had a 100% 3D peak. Retain default capture source, quality, FPS, GOP, cursor and other vendors. Use four surfaces only for native direct DXGI NVENC 60 FPS replay after a sustained probe; original profile remains fallback. The reported 88% desktop peak was not reproduced in the reference tests. Windows game capture and full audio replay remain unverified.
