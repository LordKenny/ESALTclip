# ESALT Clip 0.4.0 — montage simple

Dans Bibliothèque, sélectionne un clip puis « Ouvrir le montage ». Le studio audio existant reste disponible. La nouvelle fenêtre comprend un lecteur, une timeline, des segments vidéo sélectionnables, une piste de repères audio, un inspecteur et des actions.
- Positionne le curseur, scinde aux deux bornes du passage à enlever, sélectionne le segment et supprime-le.
- Ajoute jusqu'à 8 fichiers audio, positionnés en secondes sur le montage. Applique une position ou un volume modifié. Les sons démarrant après un segment retiré se décalent automatiquement.
- Annuler restaure le montage précédent, Réinitialiser revient au clip initial.
- Le lecteur source permet de parcourir les segments retenus. Le son original du fichier y est audible ; pour écouter le mix actuel et les sons ajoutés, génère l'aperçu complet.
- L'export MP4 réencode la vidéo en H.264 (libx264) et mixe en AAC les pistes PCM du studio et les sons importés. Il ne remplace jamais un fichier existant. Les fichiers d'origine et pistes séparées sont conservés.
- Le rendu est annulable ; les aperçus temporaires sont nettoyés à la fermeture. Pas de sauvegarde de projet de montage dans cette première version. Les réglages de mixage habituels restent enregistrés par le studio.
- Les limites de la première version : un clip source, coupes simples, sons supplémentaires, pas d'effets vidéo, pas de transitions ni de montage multipiste vidéo. Le lecteur source n'est pas le mix final ; celui-ci est rendu à la demande. FFmpeg compatible avec libx264 est requis.
- Tests automatiques : modèle de coupe, déplacement des sons, annulation et export réel de fichiers de test via FFmpeg. Interface, décodage WPF, navigation et lecture restent à valider sur Windows.

## 0.4.1
Montage intégré à la bibliothèque, sans fenêtre séparée. Timeline en temps de sortie, lecture audio PCM avec coupes et sons ajoutés, même mixeur. Appliquer le début et le gain des sons ajoutés via leurs contrôles. Projets temporaires, export non destructif. Le comportement de lecture WPF reste à tester sur Windows.

## 0.4.2 — vraie timeline multipiste
Pistes vidéo et audio d'origine liées aux coupes, une piste par son importé, règle graduée, playhead, zoom/ajuster, défilement horizontal et vertical, sélection, raccourcis C/Suppr/Espace/Ctrl+Z, déplacement des sons avec aimantation, poignées de coupe entrante/sortante (ripple), mute des pistes originales. Formes d'onde échantillonnées depuis le PCM réel sur un thread séparé ; aucune forme inventée. Le montage reste sur un seul clip source, sans déplacement de la vidéo ni sauvegarde de projet. Tests de trim, annulation et alignement ajoutés. Interface WPF à vérifier manuellement.

## 0.5.0 — Obsidian Studio
Refonte du workspace : navigation compacte uniquement dans Bibliothèque, liste de clips avec recherche, miniatures et durée réelles extraites à la demande (cache mémoire borné, un processus à la fois), lecteur central, mixeur latéral masquable, séparateurs redimensionnables, timeline pleine largeur et zoom initial adapté au clip, scrollbars sombres. Les fonctions de montage et de capture existantes sont conservées. Les blocs vidéo sont représentés par leur nom et leur durée (pas encore de filmstrip temporel). L'interface WPF et les miniatures nécessitent une validation sur Windows ; les tests existants couvrent le moteur de montage et l'updater, pas les interactions graphiques.

## 0.5.1 — bibliothèque et montage séparés
Deux entrées de navigation distinctes dans la même fenêtre. Bibliothèque : liste de clips, recherche, aperçu et bouton Monter ce clip. Montage : lecteur, mixeur et timeline sans liste de clips. Un seul AudioStudioView et un seul état de montage sont conservés ; la lecture est mise en pause lors du changement de mode, les modifications restent en mémoire, et le changement de fichier conserve la confirmation existante. Si un montage est en cours, la bibliothèque affiche son aperçu avec une indication. Le studio vide permet de revenir choisir un clip. Suppression du conteneur ScrollViewer à hauteur fixe qui centrait le workspace ; grille étirée et défilement limité aux panneaux internes. Les interactions et proportions restent à valider sur Windows.

## 0.5.2
Tête de lecture dans une couche DrawingVisual séparée ; les formes d'onde et les pistes ne sont plus redessinées à chaque mouvement. Scrubbing : curseur immédiat, décodage limité à une demande toutes les 120 ms pendant le glissement, position exacte au relâchement. Horloge de lecture à environ 30 Hz au lieu de 10 Hz. La croix masque la fenêtre dans la zone de notification Windows, sans arrêter le replay ni la capture ; le lecteur du studio est mis en pause. Clic sur l'icône pour restaurer, menu Quitter pour utiliser la fermeture propre existante. Alt+F4 et l'installation des mises à jour utilisent toujours la fermeture réelle. Pas de notification système. Windows décide si l'icône est visible directement ou dans les icônes cachées. Fluidité, capture masquée et restauration à valider sur un PC réel.
