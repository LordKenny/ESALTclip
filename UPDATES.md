# Mises à jour — 0.3.9

Recherche silencieuse au démarrage et chaque heure. Aucun téléchargement, popup, son, arrêt ou redémarrage automatique. Préférence indépendante du moteur de capture.

## Installation intégrée
La version portable générée par GitHub Actions contient le marqueur ESALTClip.portable. Dans Paramètres > Mises à jour, l'utilisateur clique sur Télécharger, puis Installer et redémarrer. Les deux opérations sont refusées si le replay, un enregistrement, une sauvegarde ou un clip ouvert dans l'éditeur est actif. Aucun arrêt automatique du replay. Le téléchargement est annulable et limité en taille et durée.

Le ZIP officiel et sa somme SHA-256 sont téléchargés en HTTPS depuis GitHub. Les chemins et tailles des entrées sont vérifiés avant extraction, puis la version de l'assembly est contrôlée. Le SHA-256 publié sur la même release vérifie l'intégrité, pas une signature indépendante.

La nouvelle version est installée dans %LOCALAPPDATA%\ESALTClip\Versions, dans un dossier unique. La version d'origine, les clips, paramètres et l'ancien FFmpeg restent intacts. Le FFmpeg embarqué plat est copié avec ses notices ; le FFmpeg installé dans PATH est retrouvé normalement. Aucun effacement de versions précédentes. Après démarrage, les anciens raccourcis portables compatibles redirigent vers la version active. Les exécutables de développement ne redirigent pas.

Retour manuel : fermer ESALT Clip puis lancer l'ancien ESALTClip.exe avec l'argument --esalt-rollback. Cela désactive la redirection vers une version plus récente pour ce lancement et rétablit l'ancienne version active. Les builds 0.3.7 n'ont pas cette fonctionnalité. Pas de rollback automatique si la nouvelle application plante après son démarrage.

## Publication
Un tag vX.Y.Z correspondant au csproj prépare une release brouillon et le ZIP autonome Windows x64 + SHA-256. FFmpeg non inclus dans le ZIP CI. Ne publier qu'après compilation et tests sur Windows. Tester deux versions portables différentes, le téléchargement corrompu, annulation, réseau hors ligne, replay actif, export en cours, redémarrage et retour manuel. Aucune publication stable automatique.

## Tests CI isolés
Le workflow Test portable updater compile deux ZIP de test (0.3.8 et 0.3.9) sans tag ni release. Le même code de préparation est exercé avec un transport local simulant les réponses GitHub : intégrité, taille, annulation, version, extraction et conservation de l'ancienne installation. Les tests ne lancent pas l'interface ni ne simulent une session de jeu ; ceux-ci restent des tests manuels. Les ZIP de test ne constituent pas une release publique.

## Validation publique 0.3.9
Exception explicitement autorisée : la branche dédiée release/v0.3.9 publie une seule release stable v0.3.9 après compilation réussie, pour tester le téléchargement réel depuis la version portable 0.3.8. Elle ne modifie pas main. La règle des brouillons reste applicable aux autres tags. Le workflow refuse de remplacer une release existante.

## 0.3.10 — barre de titre Obsidian
Barre de titre WPF personnalisée avec WindowChrome, boutons système, déplacement et redimensionnement natifs, version dérivée de l'assembly. Aucun changement dans le moteur audio/vidéo ou l'updater. Vérifier manuellement le double-clic, déplacement depuis une fenêtre agrandie, bords de redimensionnement, Alt+F4, fermeture avec replay actif, écran secondaire, mise à l'échelle DPI et comportement de Snap. Les nouvelles releases restent en brouillon avant publication.

## 0.3.11
Le téléchargement volontaire peut se faire pendant le replay. Au clic Installer et redémarrer, la fermeture normale arrête le replay, sans changer le réglage de démarrage automatique. Une sauvegarde de clip, transition de capture, enregistrement manuel ou export doit être terminé avant installation. Le tampon non sauvegardé est perdu. La notification est intégrée à la fenêtre au premier plan, sans son, notification système ni focus forcé, masquable pour la version en cours. Après le premier rendu et activation, nettoyage des versions gérées plus anciennes, uniquement si leur inventaire de fichiers est un sous-ensemble du nouveau dossier et sans liens ni jonctions. Le dossier portable initial est conservé pour ses raccourcis ; données personnelles, dossiers inconnus et dossiers verrouillés restent intacts. Le retour aux versions nettoyées n'est plus possible.
