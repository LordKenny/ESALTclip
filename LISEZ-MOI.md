# ESALT Clip 0.3.7 — Obsidian Lite

Optimisation de l’interface issue de la 0.3.6. Aucun changement dans les fichiers de capture, d’encodage ou de mixage temps réel.

- Transitions de 125–145 ms : un seul déplacement de rendu par page/onglet, sans cascade ni fondu des grandes surfaces. Le studio ne déplace pas le lecteur vidéo. Le survol de la navigation, la pression des boutons et les interrupteurs restent animés. Les listes et menus déroulants s’ouvrent immédiatement. Animations désactivables dans Apparence et suspendues quand la fenêtre est minimisée.
- Intro raccourcie à environ 510 ms. Les deux préférences d’animation sont conservées.
- Aucun timer de surveillance replay lorsque celui-ci est arrêté et aucune fermeture différée n’est en cours. Aucun timer de lecture studio lorsqu’il est en pause ou sans clip. Le timer de sauvegarde du mix reste ponctuel.
- Bibliothèque : virtualisation et recyclage des conteneurs, pas de réaffectation d’une liste inchangée, pas de hooks d’animation sur chaque ligne. Les couleurs fixes sont réutilisées. Le tableau de bord parcourt les fichiers une seule fois.
- Nouveau bouton « Fermer le clip » dans le studio : ferme le lecteur et libère les flux PCM et leur cache temporaire, sans effacer le MP4 original ni les réglages de mixage. Pour préserver la reprise rapide, un clip en pause reste chargé si on change simplement de page.
- Pas de GC forcé, de réduction artificielle du working set ni de changement de qualité vidéo/audio. Le moteur AMD reste inchangé.

## Mesure comparative
Compiler et exécuter en Release dans les deux versions. Désactiver le replay et la commande vocale, fermer tout clip ouvert, garder les mêmes conditions. Exécuter `Measure-ESALT.ps1` dans un autre PowerShell (ou coller son contenu dans le terminal). Le script échantillonne le processus ESALTClip et calcule le CPU par différence de temps CPU, normalisé au nombre de processeurs logiques, ainsi que le working set et les octets privés. Il ne mesure pas FFmpeg et ne modifie aucun réglage. Faire une mesure au repos puis une autre avec navigation identique pendant 15 secondes. Les valeurs sont des mesures locales, pas des objectifs garantis.

## Compilation et tests
`dotnet build -c Release` puis `dotnet run -c Release --no-build` depuis ce dossier. Tester le replay, F8, les changements rapides de pages/onglets, les interrupteurs, le studio (lecture/pause/export/fermeture du clip), la minimisation, la sauvegarde et le redémarrage. Compilation et performances réelles à vérifier sous Windows.

## Historique 0.3.6

# ESALT Clip 0.3.6 — Obsidian Motion Plus

- Retrait intégral de la carte de version et du slogan en bas de la navigation. La version reste visible dans la barre de titre.
- Indicateur violet mobile (260 ms), transitions directionnelles des onglets (245 ms), titre animé et cartes en cascade (260 ms + 55 ms entre groupes).
- Survol et pression des boutons, onglets, listes, réglages et éléments du studio : déplacement/échelle du contenu, sans déplacement de la zone interactive. Listes déroulantes : glissement WPF.
- Paramètres > Apparence : animations des menus désactivables immédiatement, intro indépendante. Les préférences Windows sont respectées. Sauvegarder pour conserver les choix.
- Aucun timer permanent ajouté. Moteur capture/audio inchangé; problèmes AMD non corrigés.

Compiler sous Windows avec le SDK .NET 10 depuis le dossier contenant ClipForge.csproj : `dotnet build -c Release`, puis `dotnet run -c Release --no-build`.
Tester le rendu, les clics rapides, le changement de page, les menus déroulants, le studio, la réduction des animations et le redémarrage.

## Historique 0.3.5

# ESALT Clip 0.3.5 — Obsidian Motion

Mise à jour visuelle à partir de la 0.3.4. Installer dans un nouveau dossier contenant uniquement ces sources.

- Transitions de navigation : fondu et déplacement de 9 px en 190 ms.
- Onglets : fondu et déplacement de 5 px en 150 ms. Listes déroulantes : fondu natif WPF.
- Lancement : intro du logo ESALT, trait animé et fondu vers l’interface (environ 790 ms après le premier rendu). Aucun délai ajouté au démarrage du replay.
- Paramètres > Apparence : deux interrupteurs indépendants, activés par défaut. Les animations des menus changent immédiatement à l’écran ; enregistrer les paramètres pour conserver les choix. L’intro s’applique au prochain lancement. Respect des animations de zone cliente Windows.
- Pas d’animation répétitive ni de minuterie permanente ajoutée. Pas de changement du moteur de capture, audio ou de l’éditeur. Comme avant, la sauvegarde globale des paramètres redémarre le replay si actif (le tampon précédent est vidé).

Compilation : ouvrir PowerShell dans le dossier contenant `ClipForge.csproj`, avec .NET SDK 10 et FFmpeg installés :

```powershell
dotnet build -c Release
if ($LASTEXITCODE -eq 0) { dotnet run -c Release --no-build }
```

Tests Windows à effectuer : démarrage avec intro, navigation rapide, changement d’onglets, ouverture des listes, désactivation/réactivation des transitions, sauvegarde puis redémarrage avec intro désactivée. Le moteur AMD n’est pas corrigé par cette version.

## Historique 0.3.4

# ESALT Clip 0.3.4 — Obsidian

Refonte visuelle et ergonomique basée sur la 0.3.3. Installer dans un nouveau dossier. Les clips et paramètres existants restent dans leurs dossiers habituels (`Vidéos\ClipForge` et `%LOCALAPPDATA%\ClipForge`).

- Tableau de bord : actions replay, état, dernier fichier, profil enregistré et statistiques.
- Bibliothèque/studio : liste enrichie (type, date, taille), lecteur et mixeur restylés.
- Capture : replay et enregistrement manuel séparés.
- Paramètres : sept onglets (Vidéo, Replay, Audio, Multipiste, Voix, Notifications, Diagnostic), un bouton de sauvegarde global. Le diagnostic ouvre le dossier du journal existant ; il ne lance aucun benchmark.
- Les moteurs de capture, audio, replay, configuration et encodage ne sont pas modifiés. Les problèmes AMD de la 0.3.3 ne sont pas corrigés par cette refonte.

## Compiler sur Windows

Depuis le dossier contenant `ClipForge.csproj`, avec .NET SDK 10 et FFmpeg/FFprobe disponibles :

```powershell
dotnet build -c Release
if ($LASTEXITCODE -eq 0) { dotnet run -c Release --no-build }
```

La compilation WPF et le rendu Windows ne sont pas exécutables dans l'environnement de création Linux. Vérifier les onglets, les listes déroulantes, la sauvegarde, le replay, les clips existants et l'export mixé avant distribution.

## Historique et documentation de la version 0.3.3

# ESALT Clip — 0.3.3 (version de diagnostic)

Projet source dérivé de la 0.3.0. Les données existantes restent dans Vidéos\ClipForge et %LOCALAPPDATA%\ClipForge. Installer dans un nouveau dossier, ne pas écraser la version précédente. Aucun exécutable tiers fourni.

## Installation

Windows 11 x64, SDK .NET 10, FFmpeg et FFprobe (dont ddagrab et gfxcapture), pilotes à jour. NuGet restaure NAudio 3.3.0 et System.Speech 10.0.0. Depuis le dossier contenant ClipForge.csproj :

```powershell
dotnet build -c Release
if ($LASTEXITCODE -eq 0) { dotnet run -c Release --no-build }
```

## Nouveautés

- Paramètres > commandes vocales : activation volontaire, phrase libre (par défaut « Esalt clip that »), moteur/langue Windows sélectionnable. La reconnaissance utilise le microphone Windows par défaut, pas nécessairement celui du clip. Elle est locale, démarre avec le replay, s'arrête avec lui ; aucun fichier vocal ni service distant ajouté. La phrase déclenche la même sauvegarde que F8, sous réserve d'un tampon prêt, avec un seuil de confiance de 70 % et un délai anti-double-déclenchement de 2 s. Installer un moteur de reconnaissance vocale Windows correspondant à la langue choisie si aucun n'est disponible. Certaines installations Windows ne proposent pas de moteur SAPI compatible.
- Paramètres > source vidéo : DXGI 0 inchangé ; les autres écrans et fenêtres passent désormais par Windows Graphics Capture (gfxcapture), via HMONITOR/HWND résolus au démarrage. Aucun GDI ni remplacement silencieux par un écran entier. NVENC et AMF tentent les textures D3D11 directes ; le redimensionnement de la capture manuelle tente scale_d3d11, avec repli mémoire si nécessaire. QSV et x264 conservent leur chemin mémoire. Le replay reste en résolution native. Voir la note 0.3.2 ci-dessous pour la capture WGC. Une fenêtre minimisée/protégée ou fermée peut ne pas produire d'image. Actualiser la liste si le titre change. Tester le mode fenêtré sans bordure pour CS2. FFmpeg doit inclure gfxcapture.
- Alerte lors du choix de CS2, inspirée de la documentation OBS : aucune injection, mode de confiance conservé, écran GPU direct / fenêtré sans bordure recommandé en cas d'image noire. Il ne s'agit pas d'une garantie VAC/FACEIT.
- Paramètres > audio multipiste : liste d'applications détectées (fenêtres ouvertes, sessions audio des sorties actives et anciennes sélections). Sélection jusqu'à trois processus indépendants + microphone. Les autres applications ne sont pas incluses en mode multipiste. En mode audio classique, la sortie audio choisie reste capturée intégralement. Redémarrer le replay pour appliquer tout changement de source, de commande vocale, d'encodeur ou de paramètres audio. Si une application sélectionnée n'est pas ouverte au démarrage, le moteur existant retente son ouverture.
- Mixeur : limiteur stéréo lié à attaque immédiate et relâchement progressif au lieu de l'écrêtage brutal de la somme des pistes. Limiteur FFmpeg du mix complet sans amplification automatique. Cela traite une cause possible de saturation ; une saturation déjà enregistrée dans une piste ne peut pas être réparée automatiquement. Tester des clips de 60 et 120 secondes en conditions réelles.
- Nouveaux replays multipistes : `Replay_....mp4` contient la vidéo et une seule piste stéréo mélangeant les sources enregistrées. `Replay_....mp4.tracks.m4a` contient uniquement les pistes audio AAC individuelles. Le studio utilise automatiquement ce fichier associé (aucune duplication de vidéo). Ne pas le supprimer, renommer séparément ou déplacer sans le MP4 si l'on souhaite continuer à éditer. Pour partager un clip lisible avec le lecteur Windows, le MP4 seul suffit. Le fichier `.mix.json` conserve les réglages non destructifs.
- Studio > Exporter le MP4 mixé : choisit un nouveau MP4 stéréo contenant le mute et les volumes actuels. La vidéo est copiée sans réencodage, seul le son est réencodé en AAC. Le mixage d'origine reste disponible dans le studio. Les anciens MP4 multipistes restent lisibles/éditables et peuvent être exportés vers un MP4 stéréo. Les modifications en direct n'altèrent pas automatiquement le MP4 de lecture externe.
- Les fonctionnalités précédentes sont conservées : replay auto au lancement, F8, notification personnalisée, encodeurs NVENC / AMF / QSV / x264 et studio intégré. Le replay reste en résolution native. En mode GPU direct NVIDIA, le chemin p1/ll est conservé.

## Vérifications de la version 0.3.0 (historiques)

- XML XAML et projet valides, noms uniques et événements MainWindow présents.
- Test FFmpeg 7.1.5 sous Linux : 66 secondes de vidéo synthétique + 4 tonalités, segments de 2 s, export 65 s. MP4 : 1 vidéo H.264 + 1 audio AAC. M4A associé : 4 pistes AAC avec les noms attendus. Décodage et export du mixage avec Spotify à zéro : composante 880 Hz à environ -106 dB par rapport aux autres tonalités, pic stéréo décodé 0,951 sans échantillons dépassant 1, SHA-256 du flux vidéo identique avant/après export. Ce test n'établit pas le comportement réel du moteur WPF/NAudio sur des enregistrements longs.
- Pas de SDK .NET/WPF Windows dans l'environnement de révision : compilation, reconnaissance vocale SAPI, WGC, WASAPI, NVENC/AMF/QSV et mesures FPS réelles non testés. Version de test, pas une garantie de stabilité ou compatibilité universelle.

## Recette Windows

1. Lancer ESALT, laisser le replay démarrer automatiquement, faire un F8 en mode écran GPU direct.
2. Activer commande vocale, sélectionner langue correspondante, sauvegarder et redémarrer replay. Attendre tampon prêt et dire la phrase ; vérifier création d'un clip et son de confirmation. Arrêter replay et vérifier arrêt de l'écoute.
3. Choisir les pistes dans la liste audio, activer multipiste, sauvegarder, redémarrer. Faire un clip de 65 puis 120 s ; vérifier les pistes dans ESALT et le mix dans le lecteur Windows. Tester mute/volume, réouverture et export MP4 mixé ; vérifier la vidéo et les sons dans le lecteur Windows.
4. Tester une fenêtre simple, puis CS2 (avertissement). En cas de noir, choisir explicitement l'écran GPU direct. Tester chaque écran et les différentes mises à l'échelle Windows. Ne pas désactiver le mode de confiance du jeu.
5. Tester une source disparue, la fermeture pendant l'export, et l'ancien clip multipiste. Vérifier les performances à réglages identiques avec l'ancien moteur.

Documentation : https://ffmpeg.org/ffmpeg-devices.html ; https://ffmpeg.org/ffmpeg-filters.html ; https://obsproject.com/kb/game-capture-troubleshooting/ ; https://learn.microsoft.com/dotnet/api/system.speech.recognition.speechrecognitionengine

## Vérifications 0.3.1

Contrôle statique des modifications, XML et archive. Aucun test de capture WGC ou compilation Windows réalisé dans cet environnement. Vérifier la capture de fenêtre, les FPS et la synchronisation avec un nouveau replay, ainsi que l’encodeur réellement sélectionné.

## Correctif 0.3.2 — WGC GPU direct

- Reprend la chaîne validée par l'utilisateur dans FFmpeg sous Windows : gfxcapture=hwnd=...:max_framerate=60:output_fmt=bgra directement dans filter_complex, sans lavfi, sans scale_d3d11, sans hwdownload pour NVENC direct. NVENC utilise p1/ll, bf=0 et sortie CFR pour WGC, même en capture manuelle. Le test autonome a produit une vidéo correcte et fluide de 600 images en 10 s ; il ne contenait pas d'audio.
- Le graphe audio du replay utilise désormais l'entrée 0 pour WGC et l'entrée 1 pour DXGI, avec tous les canaux existants et la sauvegarde multipiste préservée. Aucun changement dans les algorithmes de capture audio ou l'éditeur.
- La capture WGC utilise la résolution native (y compris capture manuelle). Le chemin DXGI principal reste inchangé. Les replis mémoire restent disponibles pour GPU incompatibles et x264 ; ils peuvent coûter des FPS. Une fenêtre protégée/minimisée peut toujours ne pas être capturable. Le test d'encodeur ne garantit pas la validité visuelle de chaque image.
- Tester un nouveau clip F8 en sélectionnant CS2 et NVENC, 60 FPS. Vérifier image, fluidité, son jeu/micro et pistes indépendantes. La compilation et le test audio+WGC sous Windows restent nécessaires ; aucun test matériel effectué ici.


## 0.3.3 — Diagnostic et application immédiate des réglages

- La barre de titre affiche 0.3.3 pour distinguer le nouveau build. Fermer toutes les anciennes instances avant de lancer celle-ci.
- FFmpeg/FFprobe sont recherchés d'abord dans PATH (comme la commande de test), puis près de l'exécutable et dans WinGet. Le chemin réel est enregistré.
- Sauvegarder les paramètres redémarre un replay actif et vide son ancien tampon ; les clips sauvegardés ne changent pas. Ne pas modifier les réglages pendant une sauvegarde.
- En WGC avec NVENC explicitement choisi, le replay utilise directement gfxcapture + h264_nvenc, sans test préalable de la fenêtre, sans filtre de conversion et sans repli mémoire silencieux. Le mode auto conserve ses tests de compatibilité. Aucun changement de source vidéo automatique.
- Pour WGC, l'entrée PCM connue utilise des limites de probing réduites. La progression FFmpeg (fps, frame, dup/drop, speed) et les erreurs sont journalisées dans `%LOCALAPPDATA%\ClipForge\Diagnostics\capture.log`, limité à environ 512 Kio par session de replay. Le journal contient aussi les chemins, les arguments FFmpeg et le titre de la fenêtre choisie ; vérifier ces données avant partage. Il ne contient pas les images ni le son.
- L'enregistrement de fenêtre, l'éditeur et les pistes audio doivent encore être testés sous Windows. Ces changements éliminent plusieurs différences entre le test autonome et le logiciel, sans garantir la disparition de l'image grise. Ne pas désactiver le mode de confiance CS2.
